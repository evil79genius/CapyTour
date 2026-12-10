// Mappa riservata dei supporter, con Leaflet.markercluster (wwwroot/lib/leaflet.markercluster):
// - carica i supporter con posizione e mostra un pin per ciascuno;
// - raggruppa i pin vicini in bolle con il conteggio, che si separano e si uniscono con un'animazione durante lo zoom;
// - clic su una bolla: ingrandisce sull'area; se i pin non si separano neanche allo zoom massimo, si aprono a raggiera;
// - passando sopra una bolla ne mostra l'area coperta;
// - clic su un pin: scheda con contatti, disponibilità e indirizzo.
// Le schede sono costruite con textContent: i dati inseriti dagli utenti non vengono mai interpretati come HTML.
(function () {
    'use strict';

    const script = document.currentScript;
    const dataUrl = script.dataset.dataUrl;

    const CLUSTER_RADIUS_PX = 50;
    const MAX_ZOOM = 19;
    const DEFAULT_VIEW = { center: [42.5, 12.5], zoom: 6 }; // Italia

    const mapBox = document.getElementById('supporters-map');
    const statusBox = document.getElementById('map-status');

    const map = L.map(mapBox, { maxZoom: MAX_ZOOM }).setView(DEFAULT_VIEW.center, DEFAULT_VIEW.zoom);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: MAX_ZOOM,
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
    }).addTo(map);

    const clusters = new L.MarkerClusterGroup({
        maxClusterRadius: CLUSTER_RADIUS_PX,
        // Nome letto dagli screen reader per ogni bolla.
        clusterLabel: cluster => cluster.getChildCount() + ' supporter',
        // Con molti supporter i pin vengono aggiunti a blocchi, senza bloccare la pagina.
        chunkedLoading: true,
        chunkProgress: (processed, total) => {
            if (processed < total)
                setStatus('Caricamento dei pin… ' + Math.round(processed / total * 100) + '%', 'text-muted');
            else
                showCount(total);
        }
    });
    map.addLayer(clusters);

    function setStatus(text, className) {
        statusBox.textContent = text;
        statusBox.className = 'small mb-2 ' + className;
    }

    function showCount(count) {
        setStatus(count === 1 ? '1 supporter sulla mappa.' : count + ' supporter sulla mappa.', 'text-muted');
    }

    // ---------------------------------------------------------------- schede informative

    const dateFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short', timeStyle: 'short' });

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    }

    function link(href, text) {
        const a = el('a', null, text);
        a.href = href;
        return a;
    }

    function row(label, content) {
        const div = el('div', 'supporter-card-row');
        div.append(el('span', 'text-muted', label + ': '));
        div.append(typeof content === 'string' ? document.createTextNode(content) : content);
        return div;
    }

    function supporterCard(s) {
        const card = el('div', 'supporter-card');
        card.append(el('div', 'supporter-card-name', s.name));

        if (s.email) card.append(row('Email', link('mailto:' + s.email, s.email)));
        if (s.phone) card.append(row('Telefono', link('tel:' + s.phone, s.phone)));
        if (s.deltaChat) card.append(row('Delta Chat', s.deltaChat));

        const offers = [];
        if (s.offersFood) offers.push('vitto');
        if (s.offersLodging) offers.push('alloggio');
        if (offers.length) card.append(row('Offre', offers.join(', ')));
        if (s.otherOffer) card.append(row('Altro', s.otherOffer));

        if (s.address) card.append(row('Indirizzo', s.address));
        if (s.resolvedAddress && s.resolvedAddress !== s.address) card.append(row('Posizione', s.resolvedAddress));
        card.append(row('Inserito il', dateFormat.format(new Date(s.createdAt))));
        return card;
    }

    // ---------------------------------------------------------------- caricamento

    fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(response => {
            if (!response.ok) throw new Error('HTTP ' + response.status);
            return response.json();
        })
        .then(data => {
            const supporters = data.filter(s => Number.isFinite(s.latitude) && Number.isFinite(s.longitude));
            showCount(supporters.length);

            // La scheda viene costruita solo quando si apre il popup.
            clusters.addLayers(supporters.map(s =>
                L.marker([s.latitude, s.longitude], { title: s.name, alt: s.name })
                    .bindPopup(() => supporterCard(s), { maxWidth: 320 })));

            if (supporters.length > 0) {
                const bounds = L.latLngBounds(supporters.map(s => [s.latitude, s.longitude]));
                map.fitBounds(bounds, { padding: [40, 40], maxZoom: 14 });
            }
        })
        .catch(() => setStatus('Impossibile caricare i supporter. Ricarica la pagina per riprovare.', 'text-danger'));
})();
