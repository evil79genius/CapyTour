// Gestione supporter: posizione sulla mappa liberamente modificabile (ricerca dell'indirizzo, clic, trascinamento
// o coordinate digitate). Usa gli endpoint di geocoding del modulo pubblico.
(() => {
    const script = document.currentScript;
    const geocodeUrl = script.dataset.geocodeUrl;
    const reverseUrl = script.dataset.reverseUrl;

    const form = document.getElementById('supporter-edit-form');
    const antiforgeryToken = form.querySelector('input[name="__RequestVerificationToken"]').value;
    const field = id => document.getElementById(id);
    const address = field('Address');
    const resolved = field('ResolvedAddress');
    const latitude = field('Latitude');
    const longitude = field('Longitude');
    const geocodedLatitude = field('GeocodedLatitude');
    const geocodedLongitude = field('GeocodedLongitude');
    const osmType = field('OsmType');
    const osmId = field('OsmId');
    const region = field('RegionId');
    const status = field('location-status');
    const geocodeButton = field('geocode-button');

    const map = L.map('location-map');
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19,
        attribution: '&copy; OpenStreetMap',
    }).addTo(map);

    let marker = null;

    const setStatus = (text, kind) => {
        status.textContent = text || '';
        status.className = 'small mt-1' + (kind ? ' text-' + kind : '');
    };

    const parse = value => {
        const number = Number.parseFloat(String(value).replace(',', '.'));
        return Number.isFinite(number) ? number : null;
    };

    const format = value => String(Math.round(value * 1e7) / 1e7);

    // Riferimento all'oggetto OpenStreetMap trovato per l'indirizzo: si azzera quando si rimuove la posizione.
    const clearOsm = () => {
        geocodedLatitude.value = '';
        geocodedLongitude.value = '';
        osmType.value = '';
        osmId.value = '';
    };

    const placeMarker = (lat, lon, { pan = true, zoom = null } = {}) => {
        if (!marker) {
            marker = L.marker([lat, lon], { draggable: true }).addTo(map);
            marker.on('dragend', () => {
                const point = marker.getLatLng();
                latitude.value = format(point.lat);
                longitude.value = format(point.lng);
                describe(point.lat, point.lng);
            });
        } else {
            marker.setLatLng([lat, lon]);
        }
        if (pan)
            map.setView([lat, lon], zoom ?? Math.max(map.getZoom() || 0, 16));
    };

    const removeMarker = () => {
        if (marker) {
            map.removeLayer(marker);
            marker = null;
        }
    };

    // Propone la regione in cui si trova la posizione; resta modificabile.
    const setRegion = regionId => {
        if (regionId && region.querySelector(`option[value="${regionId}"]`))
            region.value = String(regionId);
    };

    let describeAbort = null;
    const describe = async (lat, lon) => {
        describeAbort?.abort();
        describeAbort = new AbortController();
        setStatus('Ricerca del luogo…', 'muted');
        try {
            const params = new URLSearchParams({ lat: format(lat), lon: format(lon) });
            const response = await fetch(reverseUrl + '?' + params, { signal: describeAbort.signal });
            const data = await response.json().catch(() => ({}));
            if (response.ok && data.displayName) {
                resolved.value = data.displayName;
                setRegion(data.regionId);
                setStatus('Posizione aggiornata.', 'success');
            } else {
                setStatus(data.error || 'Nessuna descrizione trovata per questa posizione.', 'warning');
            }
        } catch (error) {
            if (error.name !== 'AbortError')
                setStatus('Servizio di geolocalizzazione non raggiungibile.', 'warning');
        }
    };

    const geocode = async () => {
        const text = address.value.trim();
        if (!text) {
            setStatus("Scrivi un indirizzo da cercare.", 'warning');
            return;
        }

        geocodeButton.disabled = true;
        setStatus('Ricerca dell\'indirizzo…', 'muted');
        try {
            const body = new FormData();
            body.append('address', text);
            body.append('__RequestVerificationToken', antiforgeryToken);
            const response = await fetch(geocodeUrl, { method: 'POST', body: body });
            const data = await response.json().catch(() => ({}));
            if (!response.ok) {
                setStatus(data.error || 'Indirizzo non trovato.', 'danger');
                return;
            }

            latitude.value = format(data.lat);
            longitude.value = format(data.lon);
            geocodedLatitude.value = format(data.lat);
            geocodedLongitude.value = format(data.lon);
            osmType.value = data.osmType || '';
            osmId.value = data.osmId || '';
            resolved.value = data.displayName || '';
            setRegion(data.regionId);
            placeMarker(data.lat, data.lon, { zoom: 17 });
            setStatus('Indirizzo trovato: ' + (data.displayName || ''), 'success');
        } catch {
            setStatus('Servizio di geolocalizzazione non raggiungibile.', 'danger');
        } finally {
            geocodeButton.disabled = false;
        }
    };

    geocodeButton.addEventListener('click', geocode);
    address.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
            event.preventDefault();
            geocode();
        }
    });

    map.on('click', event => {
        latitude.value = format(event.latlng.lat);
        longitude.value = format(event.latlng.lng);
        placeMarker(event.latlng.lat, event.latlng.lng, { pan: false });
        describe(event.latlng.lat, event.latlng.lng);
    });

    // Coordinate digitate a mano: il pin le segue.
    const onCoordinatesTyped = () => {
        const lat = parse(latitude.value);
        const lon = parse(longitude.value);
        if (lat !== null && lon !== null && lat >= -90 && lat <= 90 && lon >= -180 && lon <= 180) {
            latitude.value = format(lat);
            longitude.value = format(lon);
            placeMarker(lat, lon);
        } else if (!latitude.value.trim() && !longitude.value.trim()) {
            removeMarker();
            clearOsm();
        }
    };
    latitude.addEventListener('change', onCoordinatesTyped);
    longitude.addEventListener('change', onCoordinatesTyped);

    field('clear-location-button').addEventListener('click', () => {
        removeMarker();
        latitude.value = '';
        longitude.value = '';
        resolved.value = '';
        clearOsm();
        setStatus('Posizione rimossa: il supporter non comparirà sulla mappa.', 'muted');
    });

    const initialLat = parse(latitude.value);
    const initialLon = parse(longitude.value);
    if (initialLat !== null && initialLon !== null) {
        placeMarker(initialLat, initialLon, { zoom: 16 });
    } else {
        map.setView([42.5, 12.5], 5);
    }
})();
