// Gestione supporter: elenco delle email scambiate con il supporter. Il contenuto di ogni messaggio viene letto
// dal server solo quando lo si apre (a fisarmonica); aprire un messaggio ricevuto lo segna come letto, mentre
// la busta a destra permette di cambiare lo stato di lettura. In cima all'elenco «Nuova email» apre l'editor
// per scrivere al supporter; il pulsante Rispondi di ogni riga apre lo stesso editor con il messaggio citato,
// il cestino elimina definitivamente la singola email.
// Usato anche nella pagina di una conversazione (data-section-id): lì l'editor c'è solo se si può rispondere.
(() => {
    const script = document.currentScript;
    const supporterId = script.dataset.supporterId;
    const emailUrl = script.dataset.emailUrl;
    const readUrl = script.dataset.readUrl;
    const deleteAttachmentUrl = script.dataset.deleteAttachmentUrl;
    const deleteEmailUrl = script.dataset.deleteEmailUrl;
    const sendUrl = script.dataset.sendUrl;
    const maxAttachmentsSize = Number(script.dataset.maxAttachmentsSize);

    const section = document.getElementById(script.dataset.sectionId || 'supporter-emails');
    if (!section)
        return;
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]').value;

    const dateFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'full', timeStyle: 'short' });

    // ---- Stato di lettura ----

    const setReadState = (item, isRead) => {
        item.classList.toggle('email-unread', !isRead);
        const toggle = item.querySelector('.email-read-toggle');
        if (!toggle)
            return;
        toggle.setAttribute('aria-pressed', isRead ? 'true' : 'false');
        toggle.title = isRead ? 'Letta: segna come da leggere' : 'Da leggere: segna come letta';
        toggle.querySelector('.visually-hidden').textContent = isRead ? 'Letta' : 'Da leggere';
    };

    const isRead = item => !item.classList.contains('email-unread');

    const saveReadState = async (item, read) => {
        const previous = isRead(item);
        setReadState(item, read);
        try {
            const body = new URLSearchParams({
                id: item.dataset.emailId,
                read: read ? 'true' : 'false',
                __RequestVerificationToken: antiforgeryToken,
            });
            const response = await fetch(readUrl, { method: 'POST', body });
            if (!response.ok)
                throw new Error(response.status);
            const result = await response.json();
            setReadState(item, result.isRead);
        } catch {
            setReadState(item, previous);
            alert('Impossibile aggiornare lo stato di lettura dell\'email.');
        }
    };

    // ---- Contenuto del messaggio ----

    const element = (tag, className, text) => {
        const el = document.createElement(tag);
        if (className)
            el.className = className;
        if (text !== undefined)
            el.textContent = text;
        return el;
    };

    const formatAddress = a => a.name ? `${a.name} <${a.address}>` : a.address;

    const formatSize = bytes => {
        if (bytes < 1024)
            return `${bytes} B`;
        if (bytes < 1024 * 1024)
            return `${(bytes / 1024).toLocaleString('it-IT', { maximumFractionDigits: 1 })} KB`;
        return `${(bytes / 1024 / 1024).toLocaleString('it-IT', { maximumFractionDigits: 1 })} MB`;
    };

    // Il corpo HTML arriva da mittenti esterni: viene ripulito (niente script, form, contenuti incorporati,
    // gestori di eventi e link javascript:) e mostrato in un iframe sandbox in cui gli script non possono girare.
    const sanitizeHtml = html => {
        const doc = new DOMParser().parseFromString(html, 'text/html');
        doc.querySelectorAll('script, noscript, iframe, frame, frameset, object, embed, applet, form, input, button, select, textarea, meta, link[rel]:not([rel~="stylesheet"]), base')
            .forEach(el => el.remove());
        doc.querySelectorAll('*').forEach(el => {
            for (const attribute of [...el.attributes]) {
                const name = attribute.name.toLowerCase();
                const value = attribute.value.replace(/[\u0000- ]/g, '').toLowerCase();
                if (name.startsWith('on')
                    || (['href', 'src', 'action', 'formaction', 'xlink:href', 'background', 'poster'].includes(name)
                        && (value.startsWith('javascript:') || value.startsWith('vbscript:') || value.startsWith('data:text/html')))) {
                    el.removeAttribute(attribute.name);
                }
            }
        });
        const head = doc.head;
        const csp = doc.createElement('meta');
        csp.httpEquiv = 'Content-Security-Policy';
        csp.content = "default-src 'none'; img-src 'self' data: https: http:; style-src 'unsafe-inline' https: http:; font-src data: https: http:";
        head.prepend(csp);
        const base = doc.createElement('base');
        base.target = '_blank';
        head.append(base);
        const style = doc.createElement('style');
        style.textContent = 'body { margin: 0; font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; overflow-wrap: anywhere; } img { max-width: 100%; height: auto; }';
        head.prepend(style);
        return '<!DOCTYPE html>' + doc.documentElement.outerHTML;
    };

    const renderHtmlBody = (container, html) => {
        const frame = element('iframe', 'email-html-frame');
        frame.title = 'Contenuto dell\'email';
        // Stessa origine (per misurarne l'altezza) ma senza script; i link si aprono in una nuova scheda.
        frame.setAttribute('sandbox', 'allow-same-origin allow-popups allow-popups-to-escape-sandbox');
        frame.setAttribute('referrerpolicy', 'no-referrer');
        const resize = () => {
            const doc = frame.contentDocument;
            if (doc?.documentElement)
                frame.style.height = `${Math.max(doc.documentElement.scrollHeight, 60) + 2}px`;
        };
        frame.addEventListener('load', () => {
            resize();
            frame.contentDocument?.querySelectorAll('img').forEach(img => img.addEventListener('load', resize));
        });
        frame.srcdoc = sanitizeHtml(html);
        container.append(frame);
        return resize;
    };

    const renderEmail = (container, email) => {
        container.replaceChildren();

        const meta = element('dl', 'email-meta row small mb-3');
        const addMeta = (label, value) => {
            if (!value)
                return;
            meta.append(element('dt', 'col-sm-2 text-muted fw-normal', label), element('dd', 'col-sm-10 mb-1', value));
        };
        addMeta('Da', formatAddress(email.from));
        addMeta('A', email.to.map(formatAddress).join(', '));
        addMeta('Cc', email.cc.map(formatAddress).join(', '));
        addMeta('Ccn', email.bcc.map(formatAddress).join(', '));
        addMeta('Data', dateFormat.format(new Date(email.date)));
        addMeta('Oggetto', email.subject || '(senza oggetto)');
        container.append(meta);

        let resize = null;
        if (email.htmlBody) {
            resize = renderHtmlBody(container, email.htmlBody);
        } else if (email.textBody) {
            container.append(element('pre', 'email-text mb-0', email.textBody));
        } else {
            container.append(element('p', 'text-muted fst-italic mb-0', 'Messaggio senza contenuto.'));
        }

        if (email.attachments.length > 0) {
            const box = element('div', 'mt-3 email-attachments-box');
            box.append(element('div', 'small text-muted mb-1 email-attachments-title', `Allegati (${email.attachments.length})`));
            const list = element('ul', 'list-unstyled mb-0 email-attachments');
            for (const attachment of email.attachments) {
                const li = element('li', 'd-flex align-items-center');
                li.dataset.attachmentId = attachment.id;
                const link = element('a', 'link-primary text-truncate', attachment.fileName);
                link.href = attachment.url;
                link.setAttribute('download', attachment.fileName);
                const remove = element('button', 'btn btn-link btn-sm text-danger py-0 px-2 email-attachment-delete');
                remove.type = 'button';
                remove.title = `Elimina l'allegato ${attachment.fileName}`;
                remove.innerHTML = '<svg viewBox="0 0 16 16" width="14" height="14" fill="currentColor" aria-hidden="true"><path d="M5.5 5.5A.5.5 0 0 1 6 6v6a.5.5 0 0 1-1 0V6a.5.5 0 0 1 .5-.5m2.5 0a.5.5 0 0 1 .5.5v6a.5.5 0 0 1-1 0V6a.5.5 0 0 1 .5-.5m3 .5a.5.5 0 0 0-1 0v6a.5.5 0 0 0 1 0z" /><path d="M14.5 3a1 1 0 0 1-1 1H13v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V4h-.5a1 1 0 0 1-1-1V2a1 1 0 0 1 1-1H6a1 1 0 0 1 1-1h2a1 1 0 0 1 1 1h3.5a1 1 0 0 1 1 1zM4.118 4 4 4.059V13a1 1 0 0 0 1 1h6a1 1 0 0 0 1-1V4.059L11.882 4zM2.5 3h11V2h-11z" /></svg>';
                remove.append(element('span', 'visually-hidden', `Elimina l'allegato ${attachment.fileName}`));
                li.append(link, element('span', 'text-muted small ms-2 text-nowrap', formatSize(attachment.size)), remove);
                list.append(li);
            }
            box.append(list);
            container.append(box);
        }
        return resize;
    };

    // Il contenuto viene letto una volta sola, sia per mostrarlo sia per citarlo in una risposta.
    const fetchEmail = async item => {
        if (!item.emailData) {
            const response = await fetch(`${emailUrl}/${encodeURIComponent(item.dataset.emailId)}`, {
                headers: { 'Accept': 'application/json' },
            });
            if (!response.ok)
                throw new Error(response.status);
            item.emailData = await response.json();
        }
        return item.emailData;
    };

    const loadEmail = async item => {
        const container = item.querySelector('.email-body');
        container.replaceChildren(element('div', 'text-muted small', 'Caricamento…'));
        try {
            const email = await fetchEmail(item);
            item.emailResize = renderEmail(container, email);
            item.dataset.loaded = 'true';
        } catch {
            container.replaceChildren(element('div', 'text-danger small', 'Impossibile caricare l\'email. Riprova.'));
        }
    };

    // ---- Eliminazione degli allegati ----

    const paperclipIcon = '<svg viewBox="0 0 16 16" width="16" height="16" fill="currentColor" aria-hidden="true"><path d="M4.5 3a2.5 2.5 0 0 1 5 0v9a1.5 1.5 0 0 1-3 0V5a.5.5 0 0 1 1 0v7a.5.5 0 0 0 1 0V3a1.5 1.5 0 1 0-3 0v9a2.5 2.5 0 0 0 5 0V5a.5.5 0 0 1 1 0v7a3.5 3.5 0 1 1-7 0z" /></svg>';

    const setHasAttachments = (item, hasAttachments) => {
        const icon = item.querySelector('.email-attachment-icon');
        if (!hasAttachments) {
            icon?.remove();
        } else if (!icon) {
            const span = element('span', 'email-attachment-icon ms-auto');
            span.title = 'Con allegati';
            span.innerHTML = paperclipIcon;
            span.append(element('span', 'visually-hidden', 'Con allegati'));
            item.querySelector('.email-subject').after(span);
        }
    };

    const deleteAttachment = async button => {
        const li = button.closest('li');
        const item = button.closest('.email-item');
        const attachmentId = Number(li.dataset.attachmentId);
        const attachment = item.emailData?.attachments.find(a => a.id === attachmentId);
        const description = attachment ? `«${attachment.fileName}» (${formatSize(attachment.size)})` : 'selezionato';
        if (!confirm(`Eliminare definitivamente l'allegato ${description}?\n\nL'allegato verrà cancellato dal database e non potrà più essere recuperato.`))
            return;

        button.disabled = true;
        try {
            const body = new URLSearchParams({ id: attachmentId, __RequestVerificationToken: antiforgeryToken });
            const response = await fetch(deleteAttachmentUrl, { method: 'POST', body });
            // Già eliminato (ad esempio da un'altra scheda): lo si toglie comunque dall'elenco.
            if (!response.ok && response.status !== 404)
                throw new Error(response.status);
            const result = response.ok ? await response.json() : null;

            if (item.emailData)
                item.emailData.attachments = item.emailData.attachments.filter(a => a.id !== attachmentId);
            const box = li.closest('.email-attachments-box');
            li.remove();
            const remaining = box.querySelectorAll('.email-attachments li').length;
            if (remaining === 0)
                box.remove();
            else
                box.querySelector('.email-attachments-title').textContent = `Allegati (${remaining})`;
            setHasAttachments(item, result ? result.hasAttachments : remaining > 0);
        } catch {
            button.disabled = false;
            alert('Impossibile eliminare l\'allegato.');
        }
    };

    // ---- Eliminazione delle email ----

    // Nella pagina di una conversazione, dopo l'eliminazione la si ricarica da un'email rimasta
    // (numero di messaggi, sostenitori e associazioni possono cambiare); senza email rimaste si torna all'elenco.
    const conversationUrl = script.dataset.conversationUrl;
    const afterDeleteUrl = script.dataset.afterDeleteUrl;

    const deleteEmail = async button => {
        const item = button.closest('.email-item');
        const subject = item.querySelector('.email-subject')?.textContent.trim() || '(senza oggetto)';
        const date = item.querySelector('.email-date')?.textContent.trim() || '';
        if (!confirm(`Eliminare definitivamente l'email «${subject}»${date ? ` del ${date}` : ''}?\n\n`
            + 'L\'email e i suoi allegati verranno cancellati dal database e non potranno più essere recuperati. '
            + 'Le altre email della conversazione restano.'))
            return;

        button.disabled = true;
        try {
            const body = new URLSearchParams({ id: item.dataset.emailId, __RequestVerificationToken: antiforgeryToken });
            const response = await fetch(deleteEmailUrl, { method: 'POST', body });
            // Già eliminata (ad esempio da un'altra scheda): la si toglie comunque dall'elenco.
            if (!response.ok && response.status !== 404)
                throw new Error(response.status);
        } catch {
            button.disabled = false;
            alert('Impossibile eliminare l\'email.');
            return;
        }

        const list = item.closest('.email-list');
        item.remove();
        const remaining = list.querySelector('.email-item');
        if (conversationUrl) {
            window.location.href = remaining
                ? conversationUrl.replace('__id__', encodeURIComponent(remaining.dataset.emailId))
                : afterDeleteUrl;
        } else if (!remaining) {
            list.append(element('div', 'list-group-item text-muted email-empty', 'Nessuna email scambiata con questo sostenitore.'));
        }
    };

    // ---- Apertura e chiusura ----

    const toggleItem = item => {
        const header = item.querySelector('.email-header');
        const collapseElement = item.querySelector('.collapse');
        const collapse = bootstrap.Collapse.getOrCreateInstance(collapseElement, { toggle: false });
        const opening = header.getAttribute('aria-expanded') !== 'true';
        header.setAttribute('aria-expanded', opening ? 'true' : 'false');
        item.classList.toggle('email-open', opening);

        if (!opening) {
            collapse.hide();
            return;
        }
        collapse.show();
        if (item.dataset.loaded !== 'true')
            loadEmail(item);
        else
            item.emailResize?.();
        if (item.dataset.incoming === 'true' && !isRead(item))
            saveReadState(item, true);
    };

    // ---- Nuova email e risposte ----

    const composerElement = document.getElementById('emailComposer');
    const composer = composerElement ? new bootstrap.Modal(composerElement) : null;
    const composerTitle = document.getElementById('email-composer-title');
    const subjectInput = document.getElementById('compose-subject');
    const bodyElement = document.getElementById('compose-body');
    const composeError = document.getElementById('compose-error');
    const sendButton = document.getElementById('btn-compose-send');
    const emailList = section.querySelector('.email-list');
    const composeButton = section.querySelector('.email-compose');
    const editorOptions = composer ? CapyEmailEditor.options('#compose-body', '#compose-body-toolbar') : null;
    const attachmentInput = document.getElementById('compose-attachments');
    const attachmentList = document.getElementById('compose-attachment-list');
    let replyToId = null;
    let attachments = [];

    const attachmentsSize = () => attachments.reduce((total, file) => total + file.size, 0);

    const renderAttachments = () => {
        attachmentList.replaceChildren();
        attachmentList.classList.toggle('d-none', attachments.length === 0);
        attachments.forEach((file, index) => {
            const li = element('li', 'list-group-item d-flex align-items-center gap-2 py-1');
            const name = element('span', 'text-truncate', file.name);
            name.title = file.name;
            const remove = element('button', 'btn btn-link btn-sm text-danger ms-auto px-1 compose-attachment-remove');
            remove.type = 'button';
            remove.dataset.index = index;
            remove.title = `Togli ${file.name}`;
            remove.innerHTML = '<svg viewBox="0 0 16 16" width="16" height="16" fill="currentColor" aria-hidden="true"><path d="M4.646 4.646a.5.5 0 0 1 .708 0L8 7.293l2.646-2.647a.5.5 0 0 1 .708.708L8.707 8l2.647 2.646a.5.5 0 0 1-.708.708L8 8.707l-2.646 2.647a.5.5 0 0 1-.708-.708L7.293 8 4.646 5.354a.5.5 0 0 1 0-.708" /></svg>';
            remove.append(element('span', 'visually-hidden', `Togli ${file.name}`));
            li.append(name, element('span', 'text-muted small text-nowrap', formatSize(file.size)), remove);
            attachmentList.append(li);
        });
        if (attachments.length > 1) {
            const total = element('li', 'list-group-item py-1 small text-muted text-end',
                `${attachments.length} allegati, ${formatSize(attachmentsSize())} in tutto`);
            attachmentList.append(total);
        }
        const tooBig = attachmentsSize() > maxAttachmentsSize;
        attachmentList.classList.toggle('border-danger', tooBig);
        if (tooBig)
            showComposeError(`Gli allegati superano il limite di ${formatSize(maxAttachmentsSize)} in tutto: togline qualcuno.`);
        else if (composeError.dataset.attachments === 'true')
            showComposeError('');
        composeError.dataset.attachments = tooBig ? 'true' : 'false';
    };

    attachmentInput?.addEventListener('change', () => {
        for (const file of attachmentInput.files) {
            const duplicate = attachments.some(a => a.name === file.name && a.size === file.size && a.lastModified === file.lastModified);
            if (!duplicate && file.size > 0)
                attachments.push(file);
        }
        // Svuotato, così si possono aggiungere altri file (anche lo stesso dopo averlo tolto).
        attachmentInput.value = '';
        renderAttachments();
    });

    attachmentList?.addEventListener('click', event => {
        const remove = event.target.closest('.compose-attachment-remove');
        if (!remove)
            return;
        attachments.splice(Number(remove.dataset.index), 1);
        renderAttachments();
    });

    const showComposeError = message => {
        composeError.textContent = message;
        composeError.classList.toggle('d-none', !message);
    };

    const escapeHtml = text => {
        const div = document.createElement('div');
        div.textContent = text;
        return div.innerHTML;
    };

    // Contenuto del messaggio originale da citare: l'HTML viene ripulito qui di ciò che non è testo
    // (stili, script, immagini...) e poi ulteriormente filtrato da TinyMCE con gli elementi ammessi.
    const quotedContent = email => {
        if (email.htmlBody) {
            const doc = new DOMParser().parseFromString(email.htmlBody, 'text/html');
            doc.querySelectorAll('head, style, script, noscript, template, iframe, object, embed, img, svg, form, input, button, select, textarea')
                .forEach(el => el.remove());
            if (doc.body.textContent.trim())
                return doc.body.innerHTML;
        }
        if (email.textBody) {
            return email.textBody.trim().split(/\r?\n\s*\r?\n/)
                .map(paragraph => `<p>${escapeHtml(paragraph).replace(/\r?\n/g, '<br>')}</p>`)
                .join('');
        }
        return '';
    };

    const replyBody = email => {
        const intro = `Il ${dateFormat.format(new Date(email.date))}, ${formatAddress(email.from)} ha scritto:`;
        return '<p><br></p>'
            + `<p>${escapeHtml(intro)}</p>`
            + '<blockquote style="margin: 0 0 0 0.8ex; padding-left: 1ex; border-left: 2px solid #ccc; color: #555;">'
            + quotedContent(email)
            + '</blockquote>';
    };

    const replySubject = subject => {
        subject = (subject || '').trim();
        return /^re\s*:/i.test(subject) ? subject : `Re: ${subject}`;
    };

    const openComposer = (title, subject, html, replyTo) => {
        tinymce.remove('#compose-body');
        replyToId = replyTo;
        composerTitle.textContent = title;
        subjectInput.value = subject;
        bodyElement.innerHTML = html;
        attachments = [];
        attachmentInput.value = '';
        showComposeError('');
        renderAttachments();
        sendButton.disabled = false;
        composer.show();
        tinymce.init(editorOptions).then(([editor]) => {
            if (!editor)
                return;
            // Nelle risposte si scrive sopra la citazione; nelle nuove email si parte dall'oggetto.
            if (replyTo) {
                editor.focus();
                editor.selection.setCursorLocation(editor.getBody().firstChild, 0);
            } else {
                subjectInput.focus();
            }
        });
    };

    const reply = async item => {
        const button = item.querySelector('.email-reply');
        button.disabled = true;
        try {
            const email = await fetchEmail(item);
            openComposer('Rispondi', replySubject(email.subject), replyBody(email), item.dataset.emailId);
        } catch {
            alert('Impossibile caricare l\'email a cui rispondere.');
        } finally {
            button.disabled = false;
        }
    };

    composerElement?.addEventListener('hide.bs.modal', () => tinymce.remove('#compose-body'));

    sendButton?.addEventListener('click', async () => {
        const editor = tinymce.get('compose-body');
        const subject = subjectInput.value.trim();
        const html = editor ? editor.getContent() : bodyElement.innerHTML;
        if (!subject) {
            showComposeError('L\'oggetto è obbligatorio.');
            subjectInput.focus();
            return;
        }
        if (!(editor ? editor.getContent({ format: 'text' }) : bodyElement.textContent).trim()) {
            showComposeError('Il testo è obbligatorio.');
            editor?.focus();
            return;
        }

        if (attachmentsSize() > maxAttachmentsSize) {
            renderAttachments();
            return;
        }

        sendButton.disabled = true;
        showComposeError('');
        try {
            const body = new FormData();
            body.append('supporterId', supporterId);
            body.append('subject', subject);
            body.append('body', html);
            body.append('__RequestVerificationToken', antiforgeryToken);
            if (replyToId)
                body.append('replyToId', replyToId);
            for (const file of attachments)
                body.append('attachments', file, file.name);
            const response = await fetch(sendUrl, { method: 'POST', body });
            if (!response.ok) {
                let message = response.status === 413 ? 'Invio non riuscito: allegati troppo grandi.' : 'Invio non riuscito.';
                try {
                    const result = await response.json();
                    if (result.error)
                        message = `Invio non riuscito: ${result.error}`;
                } catch {
                    // Risposta senza dettagli.
                }
                throw new Error(message);
            }
            // Il server restituisce la riga della nuova email, da mettere in cima all'elenco.
            const template = document.createElement('template');
            template.innerHTML = (await response.text()).trim();
            emailList.querySelector('.email-empty')?.remove();
            if (composeButton)
                composeButton.after(template.content);
            else
                emailList.prepend(template.content);
            composer.hide();
        } catch (error) {
            sendButton.disabled = false;
            showComposeError(error.message || 'Invio non riuscito.');
        }
    });

    section.addEventListener('click', event => {
        const deleteButton = event.target.closest('.email-attachment-delete');
        if (deleteButton) {
            deleteAttachment(deleteButton);
            return;
        }
        const deleteEmailButton = event.target.closest('.email-delete');
        if (deleteEmailButton) {
            deleteEmail(deleteEmailButton);
            return;
        }
        if (composer && event.target.closest('.email-compose')) {
            openComposer('Nuova email', '', '', null);
            return;
        }
        const replyButton = event.target.closest('.email-reply');
        if (composer && replyButton) {
            reply(replyButton.closest('.email-item'));
            return;
        }
        const toggle = event.target.closest('.email-read-toggle');
        if (toggle) {
            const item = toggle.closest('.email-item');
            saveReadState(item, !isRead(item));
            return;
        }
        const header = event.target.closest('.email-header');
        if (header)
            toggleItem(header.closest('.email-item'));
    });

    section.addEventListener('keydown', event => {
        const header = event.target.closest('.email-header');
        if (header && (event.key === 'Enter' || event.key === ' ')) {
            event.preventDefault();
            toggleItem(header.closest('.email-item'));
        }
    });
})();
