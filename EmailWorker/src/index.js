// Email Worker di Cloudflare Email Routing: inoltra a CapyTour ogni email ricevuta, nel formato originale
// (message/rfc822). CapyTour la scompone e la archivia (InboundEmailController).
//
// Se CapyTour non è raggiungibile il messaggio viene salvato in R2 e accodato: il consumer della coda
// riprova con attese crescenti. Se entro 24 ore la consegna non riesce, il mittente riceve un avviso.
//
// Configurazione (wrangler.jsonc e secret):
//   CAPYTOUR_INBOUND_URL     indirizzo dell'endpoint, es. https://capytour.example.org/InboundEmail/Receive
//   CAPYTOUR_INBOUND_SECRET  segreto condiviso con CapyTour (InboundEmail:Secret): `wrangler secret put CAPYTOUR_INBOUND_SECRET`
//   BOUNCE_FROM              mittente degli avvisi di mancata consegna, su un dominio abilitato a Email Service
//   FALLBACK_ADDRESS         facoltativo: indirizzo verificato in Email Routing a cui inoltrare l'email
//                            se non è possibile nemmeno accodarla; senza, l'email viene rifiutata.
// Binding: INBOUND_BUCKET (R2), INBOUND_QUEUE (Queues, producer e consumer), EMAIL (send_email).

/** Tempo massimo per consegnare il messaggio a CapyTour, dalla ricezione. */
const DELIVERY_DEADLINE_MS = 24 * 60 * 60 * 1000;
/** Attesa prima del primo nuovo tentativo; raddoppia a ogni tentativo fino a RETRY_MAX_SECONDS. */
const RETRY_BASE_SECONDS = 5 * 60;
const RETRY_MAX_SECONDS = 60 * 60;
/** Tempo massimo di una singola chiamata a CapyTour. */
const REQUEST_TIMEOUT_MS = 30 * 1000;
/** Risposte di CapyTour per cui riprovare non serve: il messaggio non verrà mai accettato. */
const PERMANENT_STATUSES = new Set([400, 413, 415]);

export default {
    /** Email ricevuta da Email Routing. */
    async email(message, env, ctx) {
        // Il flusso raw si può leggere una volta sola: lo si legge per intero (al massimo 25 MiB).
        const raw = await new Response(message.raw).arrayBuffer();
        const info = {
            from: message.from,
            to: message.to,
            receivedAt: Date.now(),
            subject: decodeMimeWords(message.headers.get('subject') || ''),
            autoSubmitted: isAutoSubmitted(message.headers),
        };

        const outcome = await deliver(env, raw, info);
        if (outcome.delivered) {
            return;
        }
        if (outcome.permanent) {
            console.error(`Email da ${info.from} a ${info.to} rifiutata da CapyTour: ${outcome.error}`);
            message.setReject('Il messaggio non è stato accettato dal destinatario.');
            return;
        }

        console.warn(`CapyTour non disponibile per l'email da ${info.from} a ${info.to}: ${outcome.error}. Messaggio accodato.`);
        try {
            const key = `inbound/${new Date(info.receivedAt).toISOString().slice(0, 10)}/${crypto.randomUUID()}.eml`;
            await env.INBOUND_BUCKET.put(key, raw, {
                httpMetadata: { contentType: 'message/rfc822' },
                customMetadata: { from: info.from, to: info.to, receivedAt: String(info.receivedAt) },
            });
            await env.INBOUND_QUEUE.send({ key, ...info }, { delaySeconds: RETRY_BASE_SECONDS });
        } catch (error) {
            console.error(`Impossibile accodare l'email da ${info.from} a ${info.to}: ${error}`);
            if (env.FALLBACK_ADDRESS) {
                await message.forward(env.FALLBACK_ADDRESS);
            } else {
                message.setReject('Il messaggio non può essere recapitato in questo momento. Riprova più tardi.');
            }
        }
    },

    /** Nuovi tentativi di consegna dei messaggi accodati. */
    async queue(batch, env, ctx) {
        for (const msg of batch.messages) {
            try {
                await retryDelivery(env, msg);
            } catch (error) {
                // Errore imprevisto (es. R2 non disponibile): si riprova più tardi, entro gli stessi limiti.
                console.error(`Errore nella gestione di ${msg.body?.key}: ${error}`);
                msg.retry({ delaySeconds: nextDelaySeconds(msg) });
            }
        }
    },
};

async function retryDelivery(env, msg) {
    const info = msg.body;
    const object = await env.INBOUND_BUCKET.get(info.key);
    if (!object) {
        console.warn(`Messaggio ${info.key} non trovato in R2: già gestito, scartato.`);
        msg.ack();
        return;
    }

    const outcome = await deliver(env, await object.arrayBuffer(), info);
    if (outcome.delivered) {
        console.log(`Email da ${info.from} a ${info.to} consegnata a CapyTour al tentativo ${msg.attempts + 1}.`);
        await finish(env, msg, info);
        return;
    }

    const expired = Date.now() - info.receivedAt >= DELIVERY_DEADLINE_MS;
    if (outcome.permanent || expired) {
        console.error(`Email da ${info.from} a ${info.to} non consegnata (${expired ? 'oltre 24 ore' : 'rifiutata'}): ${outcome.error}`);
        await notifySender(env, info);
        await finish(env, msg, info);
        return;
    }

    msg.retry({ delaySeconds: nextDelaySeconds(msg) });
}

async function finish(env, msg, info) {
    await env.INBOUND_BUCKET.delete(info.key);
    msg.ack();
}

/** Attesa crescente, che non va oltre la scadenza: l'ultimo tentativo avviene allo scadere delle 24 ore. */
function nextDelaySeconds(msg) {
    const exponential = RETRY_BASE_SECONDS * 2 ** Math.max(0, msg.attempts - 1);
    const remaining = Math.ceil((msg.body.receivedAt + DELIVERY_DEADLINE_MS - Date.now()) / 1000);
    return Math.max(1, Math.min(exponential, RETRY_MAX_SECONDS, remaining));
}

/** Invia il messaggio a CapyTour. */
async function deliver(env, raw, info) {
    try {
        const response = await fetch(env.CAPYTOUR_INBOUND_URL, {
            method: 'POST',
            headers: {
                'Content-Type': 'message/rfc822',
                'Authorization': `Bearer ${env.CAPYTOUR_INBOUND_SECRET}`,
                'X-Envelope-From': info.from,
                'X-Envelope-To': info.to,
            },
            body: raw,
            signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
        });
        if (response.ok) {
            return { delivered: true };
        }
        const error = `HTTP ${response.status}: ${(await response.text()).slice(0, 500)}`;
        return { delivered: false, permanent: PERMANENT_STATUSES.has(response.status), error };
    } catch (error) {
        return { delivered: false, permanent: false, error: String(error) };
    }
}

/**
 * Avvisa il mittente della mancata consegna. Non si risponde a mittenti vuoti (avvisi di mancato recapito)
 * né a messaggi automatici, per non creare cicli tra risponditori automatici.
 */
async function notifySender(env, info) {
    if (!info.from || info.from === '<>' || info.autoSubmitted) {
        console.log(`Avviso di mancata consegna non inviato: mittente ${info.from || '(vuoto)'}, messaggio automatico ${info.autoSubmitted}.`);
        return;
    }
    if (!env.BOUNCE_FROM) {
        console.error('BOUNCE_FROM non configurato: impossibile avvisare il mittente.');
        return;
    }

    const receivedAt = new Date(info.receivedAt).toLocaleString('it-IT', { timeZone: 'Europe/Rome' });
    const subject = info.subject || '(senza oggetto)';
    const text = [
        'Il messaggio che hai inviato non è stato recapitato.',
        '',
        `Destinatario: ${info.to}`,
        `Oggetto: ${subject}`,
        `Ricevuto il: ${receivedAt}`,
        '',
        'Il sistema di destinazione non è stato raggiungibile per 24 ore. Ti preghiamo di inviare di nuovo il messaggio più tardi.',
        '',
        '---',
        'Questo è un messaggio automatico: non rispondere.',
    ].join('\n');

    try {
        await env.EMAIL.send({
            to: info.from,
            from: env.BOUNCE_FROM,
            subject: `Mancata consegna: ${subject}`,
            text,
        });
        console.log(`Avviso di mancata consegna inviato a ${info.from}.`);
    } catch (error) {
        console.error(`Invio dell'avviso di mancata consegna a ${info.from} non riuscito: ${error?.code ?? ''} ${error}`);
    }
}

/** RFC 3834: un messaggio con Auto-Submitted diverso da "no", o di una lista/bulk, è automatico. */
function isAutoSubmitted(headers) {
    const autoSubmitted = (headers.get('auto-submitted') || 'no').trim().toLowerCase();
    const precedence = (headers.get('precedence') || '').trim().toLowerCase();
    return autoSubmitted !== 'no' || ['bulk', 'list', 'junk', 'auto_reply'].includes(precedence);
}

/** Decodifica le parole codificate MIME (RFC 2047) di un'intestazione, es. =?UTF-8?Q?Prova_=C3=A8?=. */
function decodeMimeWords(value) {
    return value
        .replace(/(\?=)\s+(=\?)/g, '$1$2')
        .replace(/=\?([^?]+)\?([bBqQ])\?([^?]*)\?=/g, (word, charset, encoding, text) => {
            try {
                let bytes;
                if (encoding.toUpperCase() === 'B') {
                    bytes = Uint8Array.from(atob(text), c => c.charCodeAt(0));
                } else {
                    const decoded = text.replace(/_/g, ' ').replace(/=([0-9A-Fa-f]{2})/g, (_, hex) => String.fromCharCode(parseInt(hex, 16)));
                    bytes = Uint8Array.from(decoded, c => c.charCodeAt(0));
                }
                return new TextDecoder(charset.replace(/\*.*$/, '')).decode(bytes);
            } catch {
                return word;
            }
        });
}
