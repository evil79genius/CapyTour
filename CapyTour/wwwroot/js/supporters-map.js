// Mappa riservata dei supporter, con Leaflet.markercluster (wwwroot/lib/leaflet.markercluster):
// - carica i supporter con posizione e mostra un pin per ciascuno;
// - raggruppa i pin vicini in bolle con il conteggio, che si separano e si uniscono con un'animazione durante lo zoom;
// - clic su una bolla: ingrandisce sull'area; se i pin non si separano neanche allo zoom massimo, si aprono a raggiera;
// - passando sopra una bolla ne mostra l'area coperta;
// - clic su un pin: scheda con contatti, disponibilità, tag e indirizzo;
// - filtri per tag, sulla mappa e nell'elenco dei supporter senza posizione: tra tag dello stesso tipo
//   (disponibilità, regioni, altri) vale la logica "or", tra tipi diversi la logica "and";
//   un tipo senza tag scelti non filtra.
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

    // Letti prima di creare la mappa: Leaflet.markercluster chiama chunkProgress (e quindi showCount)
    // già quando il gruppo viene aggiunto alla mappa.
    const filterInputs = Array.from(document.querySelectorAll('.js-tag-filter'));
    const resetButton = document.getElementById('tag-filters-reset');
    const unlocatedRows = Array.from(document.querySelectorAll('.js-unlocated-supporter'));
    const unlocatedCount = document.getElementById('unlocated-count');
    const unlocatedEmpty = document.getElementById('unlocated-empty');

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
        let text = count === 1 ? '1 supporter sulla mappa' : count + ' supporter sulla mappa';
        if (selectedTagGroups().length > 0) text += ' con i tag scelti';
        setStatus(text + '.', 'text-muted');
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

    // Tag per id, ricevuti insieme ai supporter.
    let tagsById = new Map();

    function tagNames(s, kind) {
        return s.tagIds
            .map(id => tagsById.get(id))
            .filter(t => t && t.kind === kind)
            .map(t => t.name);
    }

    function supporterCard(s) {
        const card = el('div', 'supporter-card');
        card.append(el('div', 'supporter-card-name', s.name));

        if (s.email) card.append(row('Email', link('mailto:' + s.email, s.email)));
        if (s.phone) card.append(row('Telefono', link('tel:' + s.phone, s.phone)));
        if (s.deltaChat) card.append(row('Delta Chat', s.deltaChat));

        const offers = tagNames(s, 'offer').map(name => name.toLowerCase());
        if (offers.length) card.append(row('Offre', offers.join(', ')));
        if (s.otherOffer) card.append(row('Altro', s.otherOffer));
        const regions = tagNames(s, 'region');
        if (regions.length) card.append(row('Regione', regions.join(', ')));
        const custom = tagNames(s, 'custom');
        if (custom.length) card.append(row('Tag', custom.join(', ')));

        if (s.address) card.append(row('Indirizzo', s.address));
        if (s.resolvedAddress && s.resolvedAddress !== s.address) card.append(row('Posizione', s.resolvedAddress));
        card.append(row('Inserito il', dateFormat.format(new Date(s.createdAt))));
        return card;
    }

    // ---------------------------------------------------------------- filtri per tag

    // Pin di tutti i supporter con posizione, con i rispettivi tag.
    let entries = [];

    // Tag scelti, raggruppati per tipo: un insieme di id per ogni tipo con almeno un tag scelto.
    function selectedTagGroups() {
        const groups = new Map();
        for (const input of filterInputs) {
            if (!input.checked) continue;
            const kind = input.dataset.kind;
            if (!groups.has(kind)) groups.set(kind, new Set());
            groups.get(kind).add(Number(input.value));
        }
        return Array.from(groups.values());
    }

    // "and" tra i tipi, "or" tra i tag dello stesso tipo; nessun tag scelto = nessun filtro.
    function matches(tagIds, groups) {
        return groups.every(group => tagIds.some(id => group.has(id)));
    }

    function applyFilters(fit) {
        const selected = selectedTagGroups();
        if (resetButton) resetButton.hidden = selected.length === 0;

        let visibleRows = 0;
        for (const tr of unlocatedRows) {
            const tagIds = (tr.dataset.tagIds || '').split(' ').filter(Boolean).map(Number);
            tr.hidden = !matches(tagIds, selected);
            if (!tr.hidden) visibleRows++;
        }
        if (unlocatedCount) unlocatedCount.textContent = visibleRows;
        if (unlocatedEmpty) unlocatedEmpty.hidden = visibleRows > 0;

        const visible = entries.filter(e => matches(e.supporter.tagIds, selected));
        clusters.clearLayers();
        clusters.addLayers(visible.map(e => e.marker));
        showCount(visible.length);

        if (fit && visible.length > 0) {
            const bounds = L.latLngBounds(visible.map(e => [e.supporter.latitude, e.supporter.longitude]));
            map.fitBounds(bounds, { padding: [40, 40], maxZoom: 14 });
        }
    }

    for (const input of filterInputs)
        input.addEventListener('change', () => applyFilters(true));

    if (resetButton) {
        resetButton.addEventListener('click', () => {
            for (const input of filterInputs) input.checked = false;
            applyFilters(true);
        });
    }

    // ---------------------------------------------------------------- caricamento

    fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(response => {
            if (!response.ok) throw new Error('HTTP ' + response.status);
            return response.json();
        })
        .then(data => {
            tagsById = new Map(data.tags.map(t => [t.id, t]));
            const supporters = data.supporters.filter(s => Number.isFinite(s.latitude) && Number.isFinite(s.longitude));

            // La scheda viene costruita solo quando si apre il popup.
            entries = supporters.map(s => ({
                supporter: s,
                marker: L.marker([s.latitude, s.longitude], { title: s.name, alt: s.name })
                    .bindPopup(() => supporterCard(s), { maxWidth: 320 })
            }));

            applyFilters(true);
        })
        .catch(() => setStatus('Impossibile caricare i supporter. Ricarica la pagina per riprovare.', 'text-danger'));
})();
