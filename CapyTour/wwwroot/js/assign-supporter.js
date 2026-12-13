// Pagina di una conversazione: modale per assegnare le email senza sostenitore a un sostenitore esistente,
// cercato con i filtri della gestione sostenitori. I sostenitori vengono caricati alla prima apertura.
// I contenuti sono costruiti con textContent: i dati inseriti dagli utenti non vengono mai interpretati come HTML.
(() => {
    'use strict';

    const script = document.currentScript;
    const dataUrl = script.dataset.dataUrl;
    const MAX_RESULTS = 50;

    const modalElement = document.getElementById('assignSupporter');
    if (!modalElement)
        return;
    const summary = document.getElementById('assign-summary');
    const results = document.getElementById('assign-results');
    const assignForm = document.getElementById('assign-form');
    const { simplify } = CapySupporterFilter;
    const filter = CapySupporterFilter.create(modalElement.querySelector('.js-supporter-filter'), () => render());

    let supporters = null;
    let tagsById = new Map();
    let regionsById = new Map();

    const el = (tag, className, text) => {
        const node = document.createElement(tag);
        if (className)
            node.className = className;
        if (text !== undefined && text !== null)
            node.textContent = text;
        return node;
    };

    // "2026-12-11" -> "11/12/2026"
    const formatDay = isoDay => {
        if (!isoDay)
            return '';
        const [y, m, d] = isoDay.split('-');
        return `${d}/${m}/${y}`;
    };

    const assign = s => {
        if (!confirm(`Associare le email senza sostenitore di questa conversazione a «${s.name}»?`))
            return;
        assignForm.elements.supporterId.value = s.id;
        assignForm.submit();
    };

    const row = s => {
        const tr = el('tr');
        tr.append(el('td', 'fw-semibold', s.name));

        const contacts = el('td', 'text-break small');
        for (const value of [s.email, s.phone])
            if (value)
                contacts.append(el('div', null, value));
        tr.append(contacts);

        tr.append(el('td', 'text-nowrap small', regionsById.get(s.regionId)?.name));
        const place = el('td', 'text-break small', s.address);
        if (!s.located) {
            place.append(' ');
            place.append(el('span', 'badge text-bg-warning', 'senza posizione'));
        }
        tr.append(place);

        const tags = el('td');
        for (const id of s.tagIds) {
            const tag = tagsById.get(id);
            if (tag)
                tags.append(el('span', 'badge text-bg-secondary fw-normal me-1', tag.name));
        }
        tr.append(tags);
        const visits = el('td', 'text-nowrap small');
        for (const visit of s.plannedVisits)
            visits.append(el('div', null, formatDay(visit.date) + (visit.time ? ' ' + visit.time.slice(0, 5) : '')));
        tr.append(visits);

        const actions = el('td', 'text-end');
        const button = el('button', 'btn btn-sm btn-primary', 'Assegna');
        button.type = 'button';
        button.addEventListener('click', () => assign(s));
        actions.append(button);
        tr.append(actions);
        return tr;
    };

    function render() {
        if (!supporters)
            return;
        const f = filter.read();
        const found = supporters.filter(s => filter.matchesText(s.searchText, f) && filter.matchesSupporter(s, f));
        const shown = found.slice(0, MAX_RESULTS);
        results.replaceChildren(...shown.map(row));
        if (found.length === 0) {
            const tr = el('tr');
            const td = el('td', 'text-muted', 'Nessun sostenitore corrisponde ai filtri.');
            td.colSpan = 7;
            tr.append(td);
            results.append(tr);
        }
        summary.textContent = found.length === 0
            ? ''
            : found.length <= MAX_RESULTS
                ? (found.length === 1 ? '1 sostenitore.' : `${found.length} sostenitori.`)
                : `${found.length} sostenitori: sono mostrati i primi ${MAX_RESULTS}, restringi la ricerca.`;
        summary.className = 'small text-muted mb-2';
    }

    const load = async () => {
        try {
            const response = await fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' });
            if (!response.ok)
                throw new Error(response.status);
            const data = await response.json();
            tagsById = new Map(data.tags.map(t => [t.id, t]));
            regionsById = new Map(data.regions.map(r => [r.id, r]));
            supporters = data.supporters.map(s => ({
                ...s,
                located: Number.isFinite(s.latitude) && Number.isFinite(s.longitude),
                searchText: simplify([
                    s.name, s.email, s.phone, s.url, s.otherOffer, s.address,
                    regionsById.get(s.regionId)?.name, ...s.tagIds.map(id => tagsById.get(id)?.name)
                ].filter(Boolean).join(' ')),
            }));
            render();
        } catch {
            summary.textContent = 'Impossibile caricare i sostenitori. Chiudi e riapri per riprovare.';
            summary.className = 'small text-danger mb-2';
        }
    };

    modalElement.addEventListener('shown.bs.modal', () => {
        filter.focus();
        if (!supporters)
            load();
    });
})();
