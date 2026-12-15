// Form "Sostieni il progetto":
// - valida i campi (obbligatori e formato di email, telefono e URL) con le stesse regole del server;
// - suggerisce indirizzi mentre si digita (Photon / OpenStreetMap) e li fa scegliere con un clic;
// - verifica l'indirizzo su OpenStreetMap e mostra il pin in anteprima;
// - consente di trascinare il pin (entro una distanza massima) aggiornandone la descrizione (reverse-geocoding);
// - ricava la regione dalla posizione (non è indicabile dall'utente);
// - abilita l'invio solo quando tutti i requisiti sono soddisfatti, posizione verificata e captcha compresi.
(function () {
    'use strict';

    const script = document.currentScript;
    const geocodeUrl = script.dataset.geocodeUrl;
    const suggestUrl = script.dataset.suggestUrl;
    const reverseUrl = script.dataset.reverseUrl;
    const maxPinOffset = Number(script.dataset.maxPinOffset) || 1000;

    const SUGGEST_MIN_CHARS = 3;
    const SUGGEST_DELAY_MS = 300;

    const form = document.getElementById('supporter-form');
    const addressInput = document.getElementById('Address');
    const suggestionList = document.getElementById('address-suggestions');
    const pinLatInput = document.getElementById('PinLatitude');
    const pinLonInput = document.getElementById('PinLongitude');
    const osmTypeInput = document.getElementById('OsmType');
    const osmIdInput = document.getElementById('OsmId');
    const nameInput = document.getElementById('Name');
    const emailInput = document.getElementById('Email');
    const phoneInput = document.getElementById('Phone');
    const urlInput = document.getElementById('Url');
    const otherOfferInput = document.getElementById('OtherOffer');
    const geocodeButton = document.getElementById('geocode-button');
    const submitButton = document.getElementById('submit-button');
    const submitHint = document.getElementById('submit-hint');
    const statusBox = document.getElementById('geocode-status');
    const mapBox = document.getElementById('map');
    const mapHint = document.getElementById('map-hint');
    const offerChecks = Array.from(document.querySelectorAll('.js-offer'));
    const antiforgeryToken = form.querySelector('input[name="__RequestVerificationToken"]').value;

    let map = null;
    let marker = null;
    let origin = null;          // punto trovato da OpenStreetMap per l'indirizzo
    let originLabel = null;     // descrizione dell'indirizzo verificato
    let verifiedAddress = null; // testo dell'indirizzo verificato
    let lastValidPin = null;    // ultima posizione valida del pin
    let reverseSeq = 0;         // per ignorare risposte di reverse-geocoding superate
    let reversePending = false; // reverse-geocoding in corso: la regione del pin non è ancora nota
    let originRegion = null;    // regione dell'indirizzo verificato { id, name }
    let region = null;          // regione della posizione del pin { id, name }
    const touched = new Set();  // campi/gruppi già toccati dall'utente, di cui mostrare gli errori

    // Captcha Cloudflare Turnstile (presente solo se configurato): il widget chiama questi callback globali.
    const captchaWidget = document.getElementById('turnstile-widget');
    let captchaSolved = false;
    window.capyTurnstileSolved = () => { captchaSolved = true; updateSubmitState(); };
    window.capyTurnstileReset = () => { captchaSolved = false; updateSubmitState(); };

    // ---------------------------------------------------------------- validazione
    // Stesse regole di SupporterViewModel (lato server).

    const EMAIL_RE = /^[^@\s]+@[^@\s.]+(\.[^@\s.]+)+$/;
    const PHONE_RE = /^\+?[0-9 ]*[0-9][0-9 ]*$/;
    const URL_RE = /^https?:\/\/[^\s/?#]+\S*$/i;

    function isValidUrl(value) {
        if (!URL_RE.test(value)) {
            return false;
        }
        try {
            const url = new URL(value);
            return (url.protocol === 'http:' || url.protocol === 'https:') && url.hostname !== '';
        } catch {
            return false;
        }
    }

    const val = input => input.value.trim();

    function isVerified() {
        return verifiedAddress !== null && addressInput.value.trim() === verifiedAddress;
    }

    // Errori correnti, per campo o gruppo (chiavi = attributo data-valmsg-for dei messaggi).
    function collectErrors() {
        const errors = {};
        if (!val(nameInput)) {
            errors.Name = 'Il nome è obbligatorio.';
        } else if (val(nameInput).length > 100) {
            errors.Name = 'Il nome non può superare 100 caratteri.';
        }

        if (val(emailInput) && !EMAIL_RE.test(val(emailInput))) {
            errors.Email = 'Indirizzo email non valido.';
        } else if (val(emailInput).length > 256) {
            errors.Email = "L'email non può superare 256 caratteri.";
        }

        if (val(phoneInput) && !PHONE_RE.test(val(phoneInput))) {
            errors.Phone = "Il telefono può contenere solo cifre e spazi, con un + facoltativo all'inizio.";
        } else if (val(phoneInput).length > 50) {
            errors.Phone = 'Il telefono non può superare 50 caratteri.';
        }

        if (val(urlInput) && !isValidUrl(val(urlInput))) {
            errors.Url = 'Indica un indirizzo http:// o https:// valido.';
        } else if (val(urlInput).length > 500) {
            errors.Url = "L'URL non può superare 500 caratteri.";
        }

        if (!val(emailInput) && !val(phoneInput)) {
            errors.Contacts = 'Indica almeno un contatto tra email e telefono.';
        }

        if (val(otherOfferInput).length > 2000) {
            errors.OtherOffer = 'Il testo non può superare 2000 caratteri.';
        }
        if (!offerChecks.some(cb => cb.checked) && !val(otherOfferInput)) {
            errors.Offers = 'Indica almeno una forma di supporto: vitto, alloggio o altro.';
        }

        if (!isVerified()) {
            errors.Address = val(addressInput)
                ? "Verifica l'indirizzo sulla mappa."
                : "Indica l'indirizzo e verificalo sulla mappa.";
        } else if (reversePending) {
            errors.Address = 'Ricerca della regione della posizione in corso…';
        } else if (!region) {
            errors.Address = 'La posizione indicata non si trova in una regione italiana.';
        }

        if (captchaWidget && !captchaSolved) {
            errors.Captcha = 'Completa la verifica anti-spam.';
        }
        return errors;
    }

    const fieldInputs = { Name: nameInput, Email: emailInput, Phone: phoneInput, Url: urlInput, OtherOffer: otherOfferInput };

    function showErrors(errors) {
        // L'indirizzo ha il proprio riquadro di stato: qui si gestiscono gli altri messaggi.
        for (const key of ['Name', 'Email', 'Phone', 'Url', 'OtherOffer', 'Contacts', 'Offers']) {
            const box = form.querySelector(`[data-valmsg-for="${key}"]`);
            const message = touched.has(key) ? errors[key] : undefined;
            if (box) {
                box.textContent = message || '';
                box.classList.toggle('field-validation-error', !!message);
                box.classList.toggle('field-validation-valid', !message);
            }
            const input = fieldInputs[key];
            if (input) {
                input.classList.toggle('is-invalid', !!message);
            }
        }
    }

    function updateSubmitState() {
        const errors = collectErrors();
        showErrors(errors);
        const messages = Object.values(errors);
        submitButton.disabled = messages.length > 0;
        submitHint.hidden = messages.length === 0;
        submitHint.textContent = messages.length ? 'Per inviare: ' + messages.join(' ') : '';
        return messages.length === 0;
    }

    function setRegion(value) {
        region = value && value.id ? value : null;
    }

    const regionOf = data => data && data.regionId ? { id: data.regionId, name: data.regionName } : null;

    function setStatus(text, kind) {
        statusBox.textContent = text;
        statusBox.className = 'small mt-2 ' + (kind === 'error' ? 'text-danger' : kind === 'ok' ? 'text-success' : 'text-muted');
    }

    function setPin(latlng) {
        lastValidPin = latlng;
        pinLatInput.value = latlng.lat.toFixed(7);
        pinLonInput.value = latlng.lng.toFixed(7);
    }

    function invalidate(message) {
        verifiedAddress = null;
        origin = null;
        originLabel = null;
        lastValidPin = null;
        reverseSeq++;
        reversePending = false;
        originRegion = null;
        setRegion(null);
        pinLatInput.value = '';
        pinLonInput.value = '';
        osmTypeInput.value = '';
        osmIdInput.value = '';
        if (message) {
            setStatus(message);
        }
        updateSubmitState();
    }

    // ---------------------------------------------------------------- mappa e pin

    function describePin(label) {
        setStatus('Posizione: ' + label, 'ok');
        if (marker) {
            marker.bindPopup(document.createTextNode(label)).openPopup();
        }
    }

    function showPin(pin) {
        mapBox.hidden = false;
        mapHint.hidden = false;
        if (!map) {
            map = L.map(mapBox);
            L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
                maxZoom: 19,
                attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
            }).addTo(map);
        }
        map.invalidateSize();
        if (marker) {
            marker.setLatLng(pin);
        } else {
            marker = L.marker(pin, { draggable: true, autoPan: true, title: 'Trascina per precisare la posizione' }).addTo(map);
            marker.on('dragstart', () => marker.closePopup());
            marker.on('dragend', onDragEnd);
        }
        map.setView(pin, 17);
    }

    function hidePin() {
        mapBox.hidden = true;
        mapHint.hidden = true;
    }

    async function reverseGeocode(position) {
        const seq = ++reverseSeq;
        const distance = Math.round(origin.distanceTo(position));
        if (distance < 1) {
            reversePending = false;
            setRegion(originRegion);
            describePin(originLabel);
            updateSubmitState();
            return;
        }
        reversePending = true;
        updateSubmitState();
        setStatus('Ricerca della descrizione della nuova posizione…');
        try {
            const params = new URLSearchParams({ lat: position.lat.toFixed(7), lon: position.lng.toFixed(7) });
            const response = await fetch(reverseUrl + '?' + params);
            const data = await response.json().catch(() => ({}));
            if (seq !== reverseSeq) {
                return; // nel frattempo il pin è stato spostato di nuovo
            }
            // Come sul server: senza risposta valida si usa la regione dell'indirizzo verificato.
            if (response.ok) {
                setRegion(regionOf(data));
                describePin(`${data.displayName} (${distance} m dall'indirizzo indicato)`);
                if (!region) {
                    setStatus('La posizione indicata non si trova in una regione italiana.', 'error');
                }
            } else {
                setRegion(originRegion);
                setStatus(`Posizione precisata manualmente (${distance} m dall'indirizzo indicato). `
                    + (data.error || 'Descrizione non disponibile.'), 'ok');
            }
        } catch {
            if (seq === reverseSeq) {
                setRegion(originRegion);
                setStatus(`Posizione precisata manualmente (${distance} m dall'indirizzo indicato).`, 'ok');
            }
        }
        if (seq === reverseSeq) {
            reversePending = false;
            updateSubmitState();
        }
    }

    function onDragEnd() {
        const position = marker.getLatLng();
        if (origin.distanceTo(position) > maxPinOffset) {
            marker.setLatLng(lastValidPin);
            setStatus(`Il pin non può essere spostato a più di ${maxPinOffset} m dall'indirizzo indicato.`, 'error');
            return;
        }
        setPin(position);
        reverseGeocode(position);
    }

    // ---------------------------------------------------------------- verifica dell'indirizzo

    // query: { osmType, osmId } per un suggerimento/indirizzo già noto, altrimenti si cerca per testo.
    // keepPin: posizione scelta in precedenza (es. ricaricamento dopo un errore di validazione lato server).
    async function verify(query, keepPin) {
        const address = addressInput.value.trim();
        if (!address) {
            setStatus('Inserisci un indirizzo.', 'error');
            return false;
        }

        closeSuggestions();
        geocodeButton.disabled = true;
        submitButton.disabled = true;
        setStatus('Verifica su OpenStreetMap…');
        try {
            const body = new FormData();
            body.append('address', address);
            if (query && query.osmType && query.osmId) {
                body.append('osmType', query.osmType);
                body.append('osmId', query.osmId);
            }
            body.append('__RequestVerificationToken', antiforgeryToken);

            const response = await fetch(geocodeUrl, { method: 'POST', body: body });
            const data = await response.json().catch(() => ({}));
            if (!response.ok) {
                invalidate();
                hidePin();
                setStatus(data.error || (response.status === 429
                    ? 'Troppe richieste, riprova tra un minuto.'
                    : 'Errore durante la verifica dell\'indirizzo.'), 'error');
                return false;
            }

            if (addressInput.value.trim() !== address) {
                invalidate("L'indirizzo è cambiato: verificalo di nuovo sulla mappa.");
                return false;
            }

            verifiedAddress = address;
            origin = L.latLng(data.lat, data.lon);
            originLabel = data.displayName;
            osmTypeInput.value = data.osmType;
            osmIdInput.value = data.osmId;
            originRegion = regionOf(data);
            setRegion(originRegion);

            const pin = keepPin && origin.distanceTo(keepPin) <= maxPinOffset ? keepPin : origin;
            setPin(pin);
            showPin(pin);
            if (pin === origin) {
                reverseSeq++;
                reversePending = false;
                describePin(originLabel);
                if (!originRegion) {
                    setStatus('La posizione indicata non si trova in una regione italiana.', 'error');
                }
            } else {
                reverseGeocode(pin);
            }
            return true;
        } catch {
            invalidate();
            setStatus('Errore di rete durante la verifica dell\'indirizzo.', 'error');
            return false;
        } finally {
            geocodeButton.disabled = false;
            updateSubmitState();
        }
    }

    // ---------------------------------------------------------------- suggerimenti

    let suggestTimer = 0;
    let suggestAbort = null;
    let currentSuggestions = [];
    let activeIndex = -1;

    function closeSuggestions() {
        clearTimeout(suggestTimer);
        if (suggestAbort) {
            suggestAbort.abort();
            suggestAbort = null;
        }
        suggestionList.hidden = true;
        suggestionList.replaceChildren();
        addressInput.setAttribute('aria-expanded', 'false');
        addressInput.removeAttribute('aria-activedescendant');
        currentSuggestions = [];
        activeIndex = -1;
    }

    function setActive(index) {
        const items = suggestionList.querySelectorAll('[role="option"]');
        items.forEach((el, i) => {
            el.classList.toggle('active', i === index);
            el.setAttribute('aria-selected', i === index ? 'true' : 'false');
        });
        activeIndex = index;
        if (index >= 0 && items[index]) {
            addressInput.setAttribute('aria-activedescendant', items[index].id);
            items[index].scrollIntoView({ block: 'nearest' });
        } else {
            addressInput.removeAttribute('aria-activedescendant');
        }
    }

    function renderSuggestions(items) {
        suggestionList.replaceChildren();
        currentSuggestions = items;
        activeIndex = -1;
        if (items.length === 0) {
            const empty = document.createElement('li');
            empty.className = 'list-group-item small text-muted';
            empty.textContent = 'Nessun suggerimento: prova a scrivere l\'indirizzo completo e premi "Verifica sulla mappa".';
            suggestionList.append(empty);
        }
        items.forEach((item, i) => {
            const li = document.createElement('li');
            li.id = 'address-suggestion-' + i;
            li.className = 'list-group-item list-group-item-action small';
            li.setAttribute('role', 'option');
            li.style.cursor = 'pointer';
            li.textContent = item.label;
            // mousedown (non click) per scegliere prima che l'input perda il focus.
            li.addEventListener('mousedown', e => {
                e.preventDefault();
                chooseSuggestion(item);
            });
            li.addEventListener('mousemove', () => {
                if (activeIndex !== i) setActive(i);
            });
            suggestionList.append(li);
        });
        suggestionList.hidden = false;
        addressInput.setAttribute('aria-expanded', 'true');
    }

    async function loadSuggestions(text) {
        if (suggestAbort) {
            suggestAbort.abort();
        }
        suggestAbort = new AbortController();
        try {
            const response = await fetch(suggestUrl + '?' + new URLSearchParams({ q: text }), { signal: suggestAbort.signal });
            if (!response.ok) {
                closeSuggestions();
                return;
            }
            const items = await response.json();
            if (addressInput.value.trim() === text && document.activeElement === addressInput) {
                renderSuggestions(items);
            }
        } catch {
            // richiesta annullata o errore di rete: nessun suggerimento
        }
    }

    function scheduleSuggestions() {
        clearTimeout(suggestTimer);
        const text = addressInput.value.trim();
        if (text.length < SUGGEST_MIN_CHARS) {
            closeSuggestions();
            return;
        }
        suggestTimer = setTimeout(() => loadSuggestions(text), SUGGEST_DELAY_MS);
    }

    function chooseSuggestion(item) {
        addressInput.value = item.label;
        closeSuggestions();
        verify({ osmType: item.osmType, osmId: item.osmId });
    }

    // ---------------------------------------------------------------- eventi

    // Errori di un campo mostrati dopo che l'utente l'ha lasciato (o dopo un errore del server);
    // da quel momento si aggiornano durante la digitazione.
    for (const [key, input] of Object.entries(fieldInputs)) {
        input.addEventListener('input', updateSubmitState);
        input.addEventListener('blur', () => {
            touched.add(key);
            if (key === 'Email' || key === 'Phone') touched.add('Contacts');
            if (key === 'OtherOffer') touched.add('Offers');
            updateSubmitState();
        });
    }
    offerChecks.forEach(cb => cb.addEventListener('change', () => {
        touched.add('Offers');
        updateSubmitState();
    }));

    geocodeButton.addEventListener('click', () => verify());

    addressInput.addEventListener('input', () => {
        const serverMessage = form.querySelector('[data-valmsg-for="Address"]');
        if (serverMessage) serverMessage.textContent = '';
        if (verifiedAddress !== null && !isVerified()) {
            invalidate("L'indirizzo è cambiato: verificalo di nuovo sulla mappa o scegli un suggerimento.");
        }
        updateSubmitState();
        scheduleSuggestions();
    });

    addressInput.addEventListener('keydown', e => {
        const open = !suggestionList.hidden && currentSuggestions.length > 0;
        switch (e.key) {
            case 'ArrowDown':
                if (open) {
                    e.preventDefault();
                    setActive((activeIndex + 1) % currentSuggestions.length);
                }
                break;
            case 'ArrowUp':
                if (open) {
                    e.preventDefault();
                    setActive(activeIndex <= 0 ? currentSuggestions.length - 1 : activeIndex - 1);
                }
                break;
            case 'Enter':
                e.preventDefault();
                if (open && activeIndex >= 0) {
                    chooseSuggestion(currentSuggestions[activeIndex]);
                } else {
                    verify();
                }
                break;
            case 'Escape':
                if (!suggestionList.hidden) {
                    e.preventDefault();
                    closeSuggestions();
                }
                break;
        }
    });

    addressInput.addEventListener('blur', () => closeSuggestions());

    // Difesa aggiuntiva (es. invio con Invio da un campo): niente invio se un requisito non è soddisfatto.
    form.addEventListener('submit', e => {
        Object.keys(fieldInputs).concat(['Contacts', 'Offers']).forEach(key => touched.add(key));
        if (!updateSubmitState()) {
            e.preventDefault();
        }
    });

    // ---------------------------------------------------------------- stato iniziale
    // (anche al ricaricamento dopo un errore di validazione lato server)

    const savedLat = parseFloat(pinLatInput.value);
    const savedLon = parseFloat(pinLonInput.value);
    const savedQuery = { osmType: osmTypeInput.value, osmId: osmIdInput.value };
    // Al ricaricamento dopo un errore del server si mostrano subito gli errori dei campi compilati.
    if (form.querySelector('.field-validation-error, .validation-summary-errors')) {
        for (const [key, input] of Object.entries(fieldInputs)) {
            if (val(input)) touched.add(key);
        }
        touched.add('Contacts');
        touched.add('Offers');
    }
    invalidate();
    if (addressInput.value.trim()) {
        verify(savedQuery, Number.isFinite(savedLat) && Number.isFinite(savedLon) ? L.latLng(savedLat, savedLon) : null);
    }
})();
