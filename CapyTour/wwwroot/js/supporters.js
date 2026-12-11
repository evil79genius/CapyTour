// Form "Sostieni il progetto":
// - mostra la sezione indirizzo quando si offre vitto e/o alloggio;
// - suggerisce indirizzi mentre si digita (Photon / OpenStreetMap) e li fa scegliere con un clic;
// - verifica l'indirizzo su OpenStreetMap e mostra il pin in anteprima;
// - consente di trascinare il pin (entro una distanza massima) aggiornandone la descrizione (reverse-geocoding);
// - impedisce l'invio finché l'indirizzo non è verificato.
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
    const addressSection = document.getElementById('address-section');
    const addressInput = document.getElementById('Address');
    const suggestionList = document.getElementById('address-suggestions');
    const pinLatInput = document.getElementById('PinLatitude');
    const pinLonInput = document.getElementById('PinLongitude');
    const osmTypeInput = document.getElementById('OsmType');
    const osmIdInput = document.getElementById('OsmId');
    const regionInput = document.getElementById('RegionId');
    const geocodeButton = document.getElementById('geocode-button');
    const submitButton = document.getElementById('submit-button');
    const submitHint = document.getElementById('submit-hint');
    const statusBox = document.getElementById('geocode-status');
    const mapBox = document.getElementById('map');
    const mapHint = document.getElementById('map-hint');
    const needsAddress = Array.from(document.querySelectorAll('.js-needs-address'));
    const antiforgeryToken = form.querySelector('input[name="__RequestVerificationToken"]').value;

    let map = null;
    let marker = null;
    let origin = null;          // punto trovato da OpenStreetMap per l'indirizzo
    let originLabel = null;     // descrizione dell'indirizzo verificato
    let verifiedAddress = null; // testo dell'indirizzo verificato
    let lastValidPin = null;    // ultima posizione valida del pin
    let reverseSeq = 0;         // per ignorare risposte di reverse-geocoding superate

    // ---------------------------------------------------------------- stato del modulo

    function addressRequired() {
        return needsAddress.some(cb => cb.checked);
    }

    function isVerified() {
        return verifiedAddress !== null && addressInput.value.trim() === verifiedAddress;
    }

    function updateSubmitState() {
        const blocked = addressRequired() && !isVerified();
        submitButton.disabled = blocked;
        submitHint.hidden = !blocked;
    }

    function updateAddressVisibility() {
        addressSection.hidden = !addressRequired();
        if (!addressSection.hidden && map) {
            map.invalidateSize();
        }
        updateSubmitState();
    }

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

    // Propone la regione in cui si trova l'indirizzo (o il pin); l'utente può comunque cambiarla.
    function setRegion(regionId) {
        if (regionId && regionInput.querySelector(`option[value="${regionId}"]`))
            regionInput.value = String(regionId);
    }

    async function reverseGeocode(position) {
        const seq = ++reverseSeq;
        const distance = Math.round(origin.distanceTo(position));
        if (distance < 1) {
            describePin(originLabel);
            return;
        }
        setStatus('Ricerca della descrizione della nuova posizione…');
        try {
            const params = new URLSearchParams({ lat: position.lat.toFixed(7), lon: position.lng.toFixed(7) });
            const response = await fetch(reverseUrl + '?' + params);
            const data = await response.json().catch(() => ({}));
            if (seq !== reverseSeq) {
                return; // nel frattempo il pin è stato spostato di nuovo
            }
            if (response.ok) {
                setRegion(data.regionId);
                describePin(`${data.displayName} (${distance} m dall'indirizzo indicato)`);
            } else {
                setStatus(`Posizione precisata manualmente (${distance} m dall'indirizzo indicato). `
                    + (data.error || 'Descrizione non disponibile.'), 'ok');
            }
        } catch {
            if (seq === reverseSeq) {
                setStatus(`Posizione precisata manualmente (${distance} m dall'indirizzo indicato).`, 'ok');
            }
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
            setRegion(data.regionId);

            const pin = keepPin && origin.distanceTo(keepPin) <= maxPinOffset ? keepPin : origin;
            setPin(pin);
            showPin(pin);
            if (pin === origin) {
                reverseSeq++;
                describePin(originLabel);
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

    needsAddress.forEach(cb => cb.addEventListener('change', updateAddressVisibility));

    geocodeButton.addEventListener('click', () => verify());

    addressInput.addEventListener('input', () => {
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

    // Difesa aggiuntiva: niente invio se serve un indirizzo non ancora verificato.
    form.addEventListener('submit', e => {
        if (addressRequired() && !isVerified()) {
            e.preventDefault();
            setStatus('Verifica l\'indirizzo sulla mappa prima di inviare il modulo.', 'error');
            addressInput.focus();
        }
    });

    // ---------------------------------------------------------------- stato iniziale
    // (anche al ricaricamento dopo un errore di validazione lato server)

    const savedLat = parseFloat(pinLatInput.value);
    const savedLon = parseFloat(pinLonInput.value);
    const savedQuery = { osmType: osmTypeInput.value, osmId: osmIdInput.value };
    invalidate();
    updateAddressVisibility();
    if (addressRequired() && addressInput.value.trim()) {
        verify(savedQuery, Number.isFinite(savedLat) && Number.isFinite(savedLon) ? L.latLng(savedLat, savedLon) : null);
    }
})();
