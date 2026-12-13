// Gestione supporter: filtri, mappa (Leaflet.markercluster) ed elenco paginato, tutti nel browser.
// - I supporter vengono caricati una sola volta; ogni modifica dei filtri aggiorna subito mappa ed elenco.
// - Regioni: basta una di quelle scelte. Tag: tra tag dello stesso tipo (disponibilità, altri) vale "or",
//   tra tipi diversi "and"; regioni e tag devono valere insieme.
// - L'elenco contiene solo i supporter i cui pin sono nell'area visibile della mappa ed è paginato;
//   a richiesta elenca invece solo quelli senza posizione, nascondendo la mappa.
// - Filtri, pagina e vista della mappa sono riportati nell'indirizzo della pagina, così tornando dalla
//   modifica di un supporter si ritrova la stessa ricerca.
// I contenuti sono costruiti con textContent: i dati inseriti dagli utenti non vengono mai interpretati come HTML.
(function () {
    'use strict';

    const script = document.currentScript;
    const dataUrl = script.dataset.dataUrl;
    const editUrl = script.dataset.editUrl;
    const createUrl = script.dataset.createUrl;

    const CLUSTER_RADIUS_PX = 50;
    const MAX_ZOOM = 19;
    const DEFAULT_VIEW = { center: [42.5, 12.5], zoom: 6 }; // Italia
    const TEXT_DEBOUNCE_MS = 200;

    const $ = id => document.getElementById(id);
    const form = $('search-form');
    const textInput = $('Q');
    const visitFromInput = $('VisitFrom');
    const visitToInput = $('VisitTo');
    const hasVisitInput = $('HasVisit');
    const unreadEmailsInput = $('UnreadEmails');
    const unlocatedInput = $('Unlocated');
    const sortInput = $('Sort');
    const tagInputs = Array.from(document.querySelectorAll('.js-tag-filter'));
    const regionInputs = Array.from(document.querySelectorAll('.js-region-filter'));
    const regionSummary = $('region-filter-summary');
    const regionClear = $('region-filter-clear');
    const regionFilter = $('region-filter');
    const resetLink = $('search-reset');
    const fitInput = $('fit-results');
    const fitSwitch = $('fit-results-switch');
    const mapSection = $('map-section');
    const pageSizeInput = $('page-size');
    const statusBox = $('map-status');
    const summaryBox = $('results-summary');
    const resultsBody = $('results-body');
    const pager = $('results-pager');

    // ---------------------------------------------------------------- stato iniziale dall'indirizzo

    const initialParams = new URLSearchParams(location.search);
    let page = Math.max(1, Number.parseInt(initialParams.get('page'), 10) || 1);
    const initialSize = initialParams.get('size');
    if (initialSize && Array.from(pageSizeInput.options).some(o => o.value === initialSize))
        pageSizeInput.value = initialSize;
    if (initialParams.get('fit') === '0')
        fitInput.checked = false;

    let initialView = null;
    const viewParam = (initialParams.get('v') || '').split(',').map(Number);
    if (viewParam.length === 3 && viewParam.every(Number.isFinite))
        initialView = { center: [viewParam[0], viewParam[1]], zoom: viewParam[2] };

    // ---------------------------------------------------------------- mappa

    const map = L.map('supporters-map', { maxZoom: MAX_ZOOM })
        .setView((initialView || DEFAULT_VIEW).center, (initialView || DEFAULT_VIEW).zoom);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: MAX_ZOOM,
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
    }).addTo(map);

    const clusters = new L.MarkerClusterGroup({
        maxClusterRadius: CLUSTER_RADIUS_PX,
        clusterLabel: cluster => cluster.getChildCount() + ' supporter',
        chunkedLoading: true
    });
    map.addLayer(clusters);

    // ---------------------------------------------------------------- utilità

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    }

    function link(href, text, className) {
        const a = el('a', className, text);
        a.href = href;
        return a;
    }

    // Collegamento solo per URL http/https; altri valori (es. dati inseriti prima della validazione) come testo.
    function urlNode(value) {
        if (/^https?:\/\//i.test(value)) {
            const a = link(value, value);
            a.target = '_blank';
            a.rel = 'noopener noreferrer';
            return a;
        }
        return document.createTextNode(value);
    }

    // Minuscole e senza accenti, per una ricerca tollerante.
    function simplify(value) {
        return String(value || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    }

    const createdFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short' });
    const createdLongFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short', timeStyle: 'short' });

    // "2026-12-11" -> "11/12/2026"
    function formatDay(isoDay) {
        if (!isoDay) return '';
        const [y, m, d] = isoDay.split('-');
        return d + '/' + m + '/' + y;
    }

    function returnUrl() {
        return location.pathname + location.search;
    }

    function withReturn(url) {
        return url + '?returnUrl=' + encodeURIComponent(returnUrl());
    }

    function editHref(s) {
        return withReturn(editUrl + '/' + s.id);
    }

    // ---------------------------------------------------------------- dati

    let tagsById = new Map();
    let regionsById = new Map();
    let entries = [];      // { supporter, marker|null, search }
    let filtered = [];     // entries che rispettano i filtri

    function tagNames(s, kind) {
        return s.tagIds
            .map(id => tagsById.get(id))
            .filter(t => t && (!kind || t.kind === kind))
            .map(t => t.name);
    }

    function regionName(s) {
        return regionsById.get(s.regionId)?.name || '';
    }

    function supporterCard(s) {
        const card = el('div', 'supporter-card');
        card.append(el('div', 'supporter-card-name', s.name));

        const row = (label, content) => {
            const div = el('div', 'supporter-card-row');
            div.append(el('span', 'text-muted', label + ': '));
            div.append(typeof content === 'string' ? document.createTextNode(content) : content);
            card.append(div);
        };

        if (s.email) row('Email', link('mailto:' + s.email, s.email));
        if (s.phone) row('Telefono', link('tel:' + s.phone, s.phone));
        if (s.url) row('URL', urlNode(s.url));
        const offers = tagNames(s, 'offer').map(name => name.toLowerCase());
        if (offers.length) row('Offre', offers.join(', '));
        if (s.otherOffer) row('Altro', s.otherOffer);
        if (s.regionId) row('Regione', regionName(s));
        const custom = tagNames(s, 'custom');
        if (custom.length) row('Tag', custom.join(', '));
        if (s.address) row('Indirizzo', s.address);
        if (s.plannedVisitOn) row('Visita programmata', formatDay(s.plannedVisitOn));
        row('Inserito il', createdLongFormat.format(new Date(s.createdAt)));

        const actions = el('div', 'mt-2');
        actions.append(link(editHref(s), 'Modifica', 'btn btn-sm btn-outline-primary'));
        card.append(actions);
        return card;
    }

    // ---------------------------------------------------------------- filtri

    function readFilters() {
        const groups = new Map();
        for (const input of tagInputs) {
            if (!input.checked) continue;
            const kind = input.dataset.kind;
            if (!groups.has(kind)) groups.set(kind, new Set());
            groups.get(kind).add(Number(input.value));
        }
        // Senza posizione non c'è regione: con "solo senza posizione" le regioni scelte sono ignorate
        // (restano selezionate e tornano attive quando lo si disattiva).
        const regions = unlocatedInput.checked
            ? new Set()
            : new Set(regionInputs.filter(i => i.checked).map(i => Number(i.value)));
        return {
            terms: simplify(textInput.value).split(/\s+/).filter(Boolean),
            regions: regions,
            tagGroups: Array.from(groups.values()),
            visitFrom: visitFromInput.value || null,
            visitTo: visitToInput.value || null,
            hasVisit: hasVisitInput.checked,
            unreadEmails: unreadEmailsInput.checked,
            unlocated: unlocatedInput.checked,
        };
    }

    function matches(entry, f) {
        const s = entry.supporter;
        if (!f.terms.every(term => entry.search.includes(term))) return false;
        if (f.regions.size > 0 && !f.regions.has(s.regionId)) return false;
        if (!f.tagGroups.every(group => s.tagIds.some(id => group.has(id)))) return false;
        if (f.unreadEmails && !(s.unreadEmailCount > 0)) return false;
        if (f.unlocated && entry.marker) return false;
        if (f.hasVisit && !s.plannedVisitOn) return false;
        // Le date ISO "aaaa-mm-gg" si confrontano correttamente come stringhe.
        if (f.visitFrom && !(s.plannedVisitOn && s.plannedVisitOn >= f.visitFrom)) return false;
        if (f.visitTo && !(s.plannedVisitOn && s.plannedVisitOn <= f.visitTo)) return false;
        return true;
    }

    function hasFilters(f) {
        return f.terms.length > 0 || f.regions.size > 0 || f.tagGroups.length > 0 || f.visitFrom || f.visitTo || f.hasVisit || f.unreadEmails || f.unlocated;
    }

    const comparers = {
        Name: (a, b) => a.supporter.name.localeCompare(b.supporter.name, 'it', { sensitivity: 'base' }),
        PlannedVisit: (a, b) => {
            const x = a.supporter.plannedVisitOn, y = b.supporter.plannedVisitOn;
            if (x !== y) {
                if (!x) return 1;
                if (!y) return -1;
                return x < y ? -1 : 1;
            }
            return comparers.Name(a, b);
        },
        Newest: (a, b) => new Date(b.supporter.createdAt) - new Date(a.supporter.createdAt),
    };

    // Mostra o nasconde la mappa e il filtro delle regioni: senza posizione non c'è nulla da mostrare.
    function updateMapVisibility(unlocated) {
        const wasHidden = mapSection.hidden;
        mapSection.hidden = unlocated;
        fitSwitch.hidden = unlocated;
        if (regionFilter) regionFilter.hidden = unlocated;
        // Leaflet va informato che il contenitore è tornato visibile, per ricalcolarne le dimensioni.
        if (wasHidden && !unlocated) map.invalidateSize();
    }

    // Applica i filtri: aggiorna i pin e, se richiesto, adatta la mappa ai risultati.
    function applyFilters({ fit, keepPage } = {}) {
        const f = readFilters();
        updateMapVisibility(f.unlocated);
        resetLink.hidden = !hasFilters(f);
        filtered = entries.filter(e => matches(e, f));
        if (!keepPage) page = 1;

        const located = filtered.filter(e => e.marker);
        clusters.clearLayers();
        clusters.addLayers(located.map(e => e.marker));

        const text = filtered.length === 1 ? '1 supporter' : filtered.length + ' supporter';
        const onMap = f.unlocated || located.length === filtered.length ? '' : ' (' + located.length + ' con posizione sulla mappa)';
        statusBox.textContent = text + (hasFilters(f) ? ' corrispondono ai filtri' : ' in totale') + onMap + '.';
        statusBox.className = 'small text-muted';

        if (fit && located.length > 0) {
            const bounds = L.latLngBounds(located.map(e => [e.supporter.latitude, e.supporter.longitude]));
            const before = map.getBounds();
            map.fitBounds(bounds, { padding: [40, 40], maxZoom: 14 });
            // fitBounds non genera "moveend" se la vista non cambia: in quel caso l'elenco va aggiornato qui.
            if (!map.getBounds().equals(before)) return;
        }
        renderList();
    }

    // ---------------------------------------------------------------- elenco

    function renderList() {
        const bounds = map.getBounds();
        // Con "solo senza posizione" i filtri hanno già escluso chi ha un pin: si elencano tutti.
        const visible = unlocatedInput.checked
            ? filtered.slice()
            : filtered.filter(e => e.marker && bounds.contains([e.supporter.latitude, e.supporter.longitude]));
        visible.sort(comparers[sortInput.value] || comparers.Name);

        const size = Number(pageSizeInput.value) || 25;
        const pages = Math.max(1, Math.ceil(visible.length / size));
        page = Math.min(Math.max(1, page), pages);
        const first = (page - 1) * size;
        const shown = visible.slice(first, first + size);

        resultsBody.replaceChildren(...shown.map(resultRow));
        if (shown.length === 0) {
            const tr = el('tr');
            const td = el('td', 'text-muted', filtered.length === 0
                ? 'Nessun supporter corrisponde ai filtri.'
                : 'Nessun supporter nell\'area visibile della mappa: sposta o allontana la mappa.');
            td.colSpan = 9;
            tr.append(td);
            resultsBody.append(tr);
        }

        summaryBox.textContent = visible.length === 0
            ? ''
            : 'Supporter ' + (first + 1) + '–' + (first + shown.length) + ' di ' + visible.length
              + (unlocatedInput.checked ? ' senza posizione.' : ' nell\'area visibile della mappa.');

        renderPager(pages);
        syncUrl();
    }

    function resultRow(entry) {
        const s = entry.supporter;
        const tr = el('tr');

        const nameCell = el('td');
        nameCell.append(link(editHref(s), s.name));
        if (s.unreadEmailCount > 0) {
            const unread = el('span', 'badge rounded-pill text-bg-primary ms-1', String(s.unreadEmailCount));
            unread.title = s.unreadEmailCount === 1 ? '1 email non letta' : s.unreadEmailCount + ' email non lette';
            nameCell.append(unread);
        }
        tr.append(nameCell);

        const contacts = el('td', 'text-break small');
        if (s.email) contacts.append(wrap(link('mailto:' + s.email, s.email)));
        if (s.phone) contacts.append(wrap(link('tel:' + s.phone, s.phone)));
        if (s.url) contacts.append(wrap(urlNode(s.url)));
        tr.append(contacts);

        tr.append(el('td', 'text-break small', s.otherOffer));
        tr.append(el('td', 'text-nowrap small', regionName(s)));

        const place = el('td', 'text-break small', s.resolvedAddress || s.address);
        if (!entry.marker) {
            place.append(' ');
            place.append(el('span', 'badge text-bg-warning', 'senza posizione'));
        }
        tr.append(place);

        const tags = el('td');
        for (const name of tagNames(s)) {
            tags.append(el('span', 'badge text-bg-secondary fw-normal me-1', name));
        }
        tr.append(tags);

        tr.append(el('td', 'text-nowrap', formatDay(s.plannedVisitOn)));
        tr.append(el('td', 'text-nowrap small', createdFormat.format(new Date(s.createdAt))));

        const actions = el('td', 'text-nowrap');
        if (entry.marker) {
            const show = el('button', 'btn btn-sm btn-outline-secondary me-1', 'Mappa');
            show.type = 'button';
            show.title = 'Mostra sulla mappa';
            show.addEventListener('click', () => {
                map.getContainer().scrollIntoView({ behavior: 'smooth', block: 'center' });
                clusters.zoomToShowLayer(entry.marker, () => entry.marker.openPopup());
            });
            actions.append(show);
        }
        actions.append(link(editHref(s), 'Modifica', 'btn btn-sm btn-outline-primary'));
        tr.append(actions);
        return tr;
    }

    function wrap(node) {
        const div = el('div');
        div.append(node);
        return div;
    }

    function renderPager(pages) {
        pager.replaceChildren();
        if (pages <= 1) return;

        const item = (label, target, { active = false, disabled = false, ariaLabel = null } = {}) => {
            const li = el('li', 'page-item' + (active ? ' active' : '') + (disabled ? ' disabled' : ''));
            const button = el('button', 'page-link', label);
            button.type = 'button';
            if (ariaLabel) button.setAttribute('aria-label', ariaLabel);
            if (active) button.setAttribute('aria-current', 'page');
            if (disabled || active) {
                button.disabled = true;
            } else {
                button.addEventListener('click', () => {
                    page = target;
                    renderList();
                    resultsBody.closest('.table-responsive').scrollIntoView({ behavior: 'smooth', block: 'start' });
                });
            }
            li.append(button);
            pager.append(li);
        };
        const gap = () => {
            const li = el('li', 'page-item disabled');
            li.append(el('span', 'page-link', '…'));
            pager.append(li);
        };

        item('‹', page - 1, { disabled: page === 1, ariaLabel: 'Pagina precedente' });
        const from = Math.max(1, page - 2);
        const to = Math.min(pages, page + 2);
        if (from > 1) {
            item('1', 1);
            if (from > 2) gap();
        }
        for (let p = from; p <= to; p++) item(String(p), p, { active: p === page });
        if (to < pages) {
            if (to < pages - 1) gap();
            item(String(pages), pages);
        }
        item('›', page + 1, { disabled: page === pages, ariaLabel: 'Pagina successiva' });
    }

    // ---------------------------------------------------------------- indirizzo della pagina

    function syncUrl() {
        const params = new URLSearchParams();
        const q = textInput.value.trim();
        if (q) params.set('q', q);
        for (const input of regionInputs) if (input.checked) params.append('regionIds', input.value);
        for (const input of tagInputs) if (input.checked) params.append('tagIds', input.value);
        if (visitFromInput.value) params.set('visitFrom', visitFromInput.value);
        if (visitToInput.value) params.set('visitTo', visitToInput.value);
        if (hasVisitInput.checked) params.set('hasVisit', 'true');
        if (unreadEmailsInput.checked) params.set('unreadEmails', 'true');
        if (unlocatedInput.checked) params.set('unlocated', 'true');
        if (sortInput.value && sortInput.value !== 'Name') params.set('sort', sortInput.value);
        if (page > 1) params.set('page', String(page));
        if (pageSizeInput.value !== '25') params.set('size', pageSizeInput.value);
        if (!fitInput.checked) params.set('fit', '0');
        const center = map.getCenter();
        params.set('v', center.lat.toFixed(5) + ',' + center.lng.toFixed(5) + ',' + map.getZoom());

        const query = params.toString();
        history.replaceState(null, '', location.pathname + (query ? '?' + query : ''));

        // Il pulsante "Nuovo supporter" riporta qui con la stessa ricerca.
        for (const a of document.querySelectorAll('.js-keep-return'))
            a.href = withReturn(createUrl);
    }

    // ---------------------------------------------------------------- menu delle regioni

    // Testo del menu chiuso: tutte, i nomi scelti, oppure i primi nomi e quante altre.
    function updateRegionSummary() {
        if (!regionSummary) return;
        const names = regionInputs.filter(i => i.checked).map(i => i.dataset.name);
        regionSummary.textContent = names.length === 0
            ? 'Tutte le regioni'
            : names.length <= 3
                ? names.join(', ')
                : names.slice(0, 2).join(', ') + ' e altre ' + (names.length - 2);
        regionSummary.closest('button').title = names.join(', ');
    }

    for (const input of regionInputs)
        input.addEventListener('change', updateRegionSummary);

    if (regionClear) {
        regionClear.addEventListener('click', () => {
            for (const input of regionInputs) input.checked = false;
            updateRegionSummary();
            applyFilters({ fit: fitInput.checked });
        });
    }

    updateRegionSummary();

    // ---------------------------------------------------------------- eventi

    form.addEventListener('submit', event => {
        event.preventDefault();
        applyFilters({ fit: fitInput.checked });
    });

    let textTimer = 0;
    textInput.addEventListener('input', () => {
        clearTimeout(textTimer);
        textTimer = setTimeout(() => applyFilters({ fit: fitInput.checked }), TEXT_DEBOUNCE_MS);
    });

    for (const input of [visitFromInput, visitToInput, hasVisitInput, unreadEmailsInput, unlocatedInput, ...regionInputs, ...tagInputs])
        input.addEventListener('change', () => applyFilters({ fit: fitInput.checked }));

    // Cambiano solo l'elenco, non i pin.
    for (const input of [sortInput, pageSizeInput]) {
        input.addEventListener('change', () => {
            page = 1;
            renderList();
        });
    }

    fitInput.addEventListener('change', () => {
        if (fitInput.checked) applyFilters({ fit: true, keepPage: true });
        else syncUrl();
    });

    resetLink.addEventListener('click', event => {
        event.preventDefault();
        textInput.value = '';
        visitFromInput.value = '';
        visitToInput.value = '';
        hasVisitInput.checked = false;
        unreadEmailsInput.checked = false;
        unlocatedInput.checked = false;
        for (const input of [...regionInputs, ...tagInputs]) input.checked = false;
        updateRegionSummary();
        applyFilters({ fit: fitInput.checked });
    });

    // Spostando o ingrandendo la mappa cambia l'insieme dei supporter elencati.
    let ready = false;
    map.on('moveend', () => {
        if (!ready) return;
        page = 1;
        renderList();
    });

    // ---------------------------------------------------------------- caricamento

    fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(response => {
            if (!response.ok) throw new Error('HTTP ' + response.status);
            return response.json();
        })
        .then(data => {
            tagsById = new Map(data.tags.map(t => [t.id, t]));
            regionsById = new Map(data.regions.map(r => [r.id, r]));
            entries = data.supporters.map(s => {
                const located = Number.isFinite(s.latitude) && Number.isFinite(s.longitude);
                return {
                    supporter: s,
                    // La scheda viene costruita solo quando si apre il popup.
                    marker: located
                        ? L.marker([s.latitude, s.longitude], { title: s.name, alt: s.name })
                            .bindPopup(() => supporterCard(s), { maxWidth: 320 })
                        : null,
                    search: simplify([
                        s.name, s.email, s.phone, s.url, s.otherOffer, s.address, s.resolvedAddress,
                        regionName(s), ...tagNames(s)
                    ].filter(Boolean).join(' ')),
                };
            });

            // Con una vista salvata nell'indirizzo (ritorno dalla modifica) la mappa resta dov'era.
            ready = true;
            applyFilters({ fit: !initialView && fitInput.checked, keepPage: true });
        })
        .catch(() => {
            statusBox.textContent = 'Impossibile caricare i supporter. Ricarica la pagina per riprovare.';
            statusBox.className = 'small text-danger';
        });
})();
