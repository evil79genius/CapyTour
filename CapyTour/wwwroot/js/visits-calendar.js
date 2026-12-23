// Calendario delle visite programmate ai supporter.
// - Vista mensile (griglia di settimane da lunedì a domenica) o settimanale; più visite nello stesso giorno.
// - Ogni visita mostra l'ora (se indicata), il nome del supporter (collegato alla sua modifica) e i suoi tag.
//   Nello stesso giorno le visite arrivano dal server già ordinate: prima quelle senza ora, poi per ora.
// - Filtri per regione e per tag, applicati subito. Regioni: basta una di quelle scelte. Tag: tra tag della stessa
//   tipologia vale "or", tra tipologie diverse "and"; regioni e tag devono valere insieme.
// - Vista, periodo, regioni e tag scelti sono riportati nell'indirizzo della pagina, così tornando dalla modifica
//   di un supporter si ritrova lo stesso calendario.
// Le date sono gestite come giorni locali ("aaaa-mm-gg") e le ore come "hh:mm", senza fusi.
// I contenuti sono costruiti con textContent: i dati inseriti dagli utenti non vengono mai interpretati come HTML.
(function () {
    'use strict';

    const script = document.currentScript;
    const dataUrl = script.dataset.dataUrl;
    const editUrl = script.dataset.editUrl;

    const MONTH_VISIBLE_PER_DAY = 3;

    const $ = id => document.getElementById(id);
    const calendarBox = $('calendar');
    const titleBox = $('calendar-title');
    const statusBox = $('calendar-status');
    const filtersBox = $('tag-filters');
    const filterGroupsBox = $('tag-filter-groups');
    const resetButton = $('filters-reset');
    const regionInputs = Array.from(document.querySelectorAll('.js-region-filter'));
    const regionSummary = $('region-filter-summary');
    const viewInputs = Array.from(document.querySelectorAll('input[name="calendar-view"]'));

    // ---------------------------------------------------------------- date

    const pad = n => String(n).padStart(2, '0');
    const toIso = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
    function parseIso(value) {
        const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value || '');
        if (!match) return null;
        const d = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
        return Number.isNaN(d.getTime()) ? null : d;
    }
    const addDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
    const startOfWeek = d => addDays(d, -((d.getDay() + 6) % 7)); // lunedì
    const startOfMonth = d => new Date(d.getFullYear(), d.getMonth(), 1);
    const todayIso = () => toIso(new Date());

    const monthTitle = new Intl.DateTimeFormat('it-IT', { month: 'long', year: 'numeric' });
    const dayLong = new Intl.DateTimeFormat('it-IT', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    const dayShort = new Intl.DateTimeFormat('it-IT', { day: 'numeric', month: 'short' });
    const weekdayShort = new Intl.DateTimeFormat('it-IT', { weekday: 'short' });
    const dateShort = new Intl.DateTimeFormat('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric' });

    const capitalize = text => text.charAt(0).toUpperCase() + text.slice(1);

    // ---------------------------------------------------------------- stato

    const params = new URLSearchParams(location.search);
    let view = params.get('view') === 'week' ? 'week' : 'month';
    let anchor = parseIso(params.get('date')) || new Date();
    const initialRegionIds = new Set(params.getAll('regionIds').map(Number));
    const initialTagIds = new Set(params.getAll('tagIds').map(Number));

    let tagsById = new Map();
    let tagKinds = [];  // tipologie dei tag ({ id, description, freeAdd }), nell'ordine in cui presentarle
    let kindsById = new Map();
    let tagOrder = new Map();  // posizione di ogni tag nell'elenco (per tipo e nome), per ordinarli nelle visite
    let visits = [];        // { id, name, date, time, regionId, tagIds }, con time "hh:mm" o null e regionId null senza posizione
    let filterInputs = [];

    for (const input of viewInputs) input.checked = input.value === view;
    for (const input of regionInputs) input.checked = initialRegionIds.has(Number(input.value));

    // ---------------------------------------------------------------- utilità DOM

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    }

    function button(className, text, onClick) {
        const b = el('button', className, text);
        b.type = 'button';
        b.addEventListener('click', onClick);
        return b;
    }

    function editHref(visit) {
        return editUrl + '/' + visit.id + '?returnUrl=' + encodeURIComponent(location.pathname + location.search);
    }

    // ---------------------------------------------------------------- filtri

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

    function readFilters() {
        return {
            regions: new Set(regionInputs.filter(i => i.checked).map(i => Number(i.value))),
            tagGroups: selectedTagGroups(),
        };
    }

    function matches(visit, filters) {
        if (filters.regions.size > 0 && !filters.regions.has(visit.regionId)) return false;
        return filters.tagGroups.every(group => visit.tagIds.some(id => group.has(id)));
    }

    // Testo del menu chiuso: tutte, i nomi scelti, oppure i primi nomi e quante altre.
    function updateRegionSummary() {
        const names = regionInputs.filter(i => i.checked).map(i => i.dataset.name);
        regionSummary.textContent = names.length === 0
            ? 'Tutte le regioni'
            : names.length <= 3
                ? names.join(', ')
                : names.slice(0, 2).join(', ') + ' e altre ' + (names.length - 2);
        regionSummary.closest('button').title = names.join(', ');
    }

    // Numero di visite di ogni regione, accanto al nome.
    function showRegionCounts() {
        const counts = new Map();
        for (const v of visits) counts.set(v.regionId, (counts.get(v.regionId) || 0) + 1);
        for (const input of regionInputs)
            input.closest('label').querySelector('.js-region-count').textContent = String(counts.get(Number(input.value)) || 0);
    }

    function clearRegions() {
        for (const input of regionInputs) input.checked = false;
        updateRegionSummary();
    }

    for (const input of regionInputs) {
        input.addEventListener('change', () => {
            updateRegionSummary();
            render();
        });
    }
    $('region-filter-clear').addEventListener('click', () => {
        clearRegions();
        render();
    });
    updateRegionSummary();

    // Solo i tag presenti in almeno una visita, con il numero di visite.
    function buildFilters() {
        const counts = new Map();
        for (const v of visits) for (const id of v.tagIds) counts.set(id, (counts.get(id) || 0) + 1);

        filterGroupsBox.replaceChildren();
        filterInputs = [];
        for (const kind of tagKinds) {
            const tags = Array.from(tagsById.values()).filter(t => t.kindId === kind.id && counts.has(t.id));
            if (tags.length === 0) continue;

            const row = el('div', 'd-flex flex-wrap align-items-center gap-1 mb-1');
            row.append(el('span', 'small text-muted me-1', kind.description + ':'));
            for (const tag of tags) {
                const id = 'calendar-tag-' + tag.id;
                const input = el('input', 'btn-check');
                input.type = 'checkbox';
                input.id = id;
                input.value = String(tag.id);
                input.dataset.kind = String(kind.id);
                input.autocomplete = 'off';
                input.checked = initialTagIds.has(tag.id);
                input.addEventListener('change', render);
                filterInputs.push(input);

                const label = el('label', 'btn btn-sm btn-outline-secondary', tag.name + ' ');
                label.htmlFor = id;
                label.append(el('span', 'badge text-bg-light', String(counts.get(tag.id))));
                row.append(input, label);
            }
            filterGroupsBox.append(row);
        }
        filtersBox.hidden = filterInputs.length === 0;
    }

    resetButton.addEventListener('click', () => {
        for (const input of filterInputs) input.checked = false;
        clearRegions();
        render();
    });

    // ---------------------------------------------------------------- disegno

    function visitItem(visit) {
        const item = el('div', 'vc-event');
        const link = el('a', 'vc-event-name');
        if (visit.time) {
            link.append(el('span', 'vc-event-time', visit.time));
            link.append(' ');
        }
        link.append(visit.name);
        link.href = editHref(visit);
        link.title = visit.time ? visit.time + ' ' + visit.name : visit.name;
        item.append(link);

        const tags = visit.tagIds
            .map(id => tagsById.get(id))
            .filter(Boolean)
            .sort((a, b) => tagOrder.get(a.id) - tagOrder.get(b.id));
        if (tags.length) {
            const list = el('div', 'vc-event-tags');
            for (const tag of tags)
                list.append(el('span', 'badge fw-normal ' + (kindsById.get(tag.kindId)?.freeAdd ? 'vc-tag-free' : 'vc-tag-fixed'), tag.name));
            item.append(list);
        }
        return item;
    }

    function dayCell(day, byDay, { outside, limit }) {
        const iso = toIso(day);
        const dayVisits = byDay.get(iso) || [];
        const cell = el('div', 'vc-day' + (outside ? ' vc-outside' : '') + (iso === todayIso() ? ' vc-today' : ''));
        cell.setAttribute('role', 'gridcell');
        cell.setAttribute('aria-label', dayLong.format(day) + (dayVisits.length
            ? ', ' + dayVisits.length + (dayVisits.length === 1 ? ' visita' : ' visite') : ''));

        const head = el('div', 'vc-day-head');
        if (view === 'week') {
            head.append(el('span', 'vc-weekday', weekdayShort.format(day)));
            head.append(el('span', 'vc-day-number', dayShort.format(day)));
        } else {
            // Clic sul numero del giorno: vista settimanale di quel giorno.
            const number = button('vc-day-number btn btn-link p-0', String(day.getDate()), () => goToWeek(day));
            number.title = 'Vista settimanale';
            number.setAttribute('aria-label', 'Vista settimanale del ' + dayShort.format(day));
            head.append(number);
        }
        if (dayVisits.length > 0 && view === 'week')
            head.append(el('span', 'badge rounded-pill text-bg-primary ms-auto', String(dayVisits.length)));
        cell.append(head);

        const shown = limit ? dayVisits.slice(0, limit) : dayVisits;
        for (const visit of shown) cell.append(visitItem(visit));
        if (dayVisits.length > shown.length) {
            const more = dayVisits.length - shown.length;
            cell.append(button('btn btn-link btn-sm p-0 vc-more', '+' + more + (more === 1 ? ' altra' : ' altre'), () => goToWeek(day)));
        }
        return cell;
    }

    function weekdayHeader() {
        const row = el('div', 'vc-weekdays');
        row.setAttribute('role', 'row');
        const monday = startOfWeek(new Date());
        for (let i = 0; i < 7; i++) {
            const h = el('div', 'vc-weekday-name', weekdayShort.format(addDays(monday, i)));
            h.setAttribute('role', 'columnheader');
            row.append(h);
        }
        return row;
    }

    function periodRange() {
        if (view === 'week') {
            const from = startOfWeek(anchor);
            return { from, to: addDays(from, 6) };
        }
        const first = startOfMonth(anchor);
        const last = new Date(anchor.getFullYear(), anchor.getMonth() + 1, 0);
        return { from: startOfWeek(first), to: addDays(startOfWeek(last), 6), first, last };
    }

    function render() {
        const filters = readFilters();
        resetButton.hidden = filters.regions.size === 0 && filters.tagGroups.length === 0;
        const range = periodRange();
        const fromIso = toIso(range.from), toIsoDay = toIso(range.to);

        // Visite del periodo mostrato (in vista mensile anche i giorni dei mesi adiacenti).
        const inRange = visits.filter(v => v.date >= fromIso && v.date <= toIsoDay);
        const shown = inRange.filter(v => matches(v, filters));
        const byDay = new Map();
        for (const v of shown) {
            if (!byDay.has(v.date)) byDay.set(v.date, []);
            byDay.get(v.date).push(v);
        }

        calendarBox.replaceChildren();
        calendarBox.className = 'visits-calendar vc-view-' + view;
        calendarBox.setAttribute('role', 'grid');

        if (view === 'month') {
            titleBox.textContent = capitalize(monthTitle.format(anchor));
            calendarBox.append(weekdayHeader());
            for (let weekStart = range.from; weekStart <= range.to; weekStart = addDays(weekStart, 7)) {
                const row = el('div', 'vc-week');
                row.setAttribute('role', 'row');
                for (let i = 0; i < 7; i++) {
                    const day = addDays(weekStart, i);
                    row.append(dayCell(day, byDay, { outside: day.getMonth() !== anchor.getMonth(), limit: MONTH_VISIBLE_PER_DAY }));
                }
                calendarBox.append(row);
            }
        } else {
            titleBox.textContent = dayShort.format(range.from) + ' – ' + dayShort.format(range.to) + ' ' + range.to.getFullYear();
            const row = el('div', 'vc-week');
            row.setAttribute('role', 'row');
            for (let i = 0; i < 7; i++) row.append(dayCell(addDays(range.from, i), byDay, { outside: false, limit: 0 }));
            calendarBox.append(row);
        }

        renderStatus(range, shown.length, inRange.length - shown.length, filters);
        syncUrl();
    }

    function renderStatus(range, shownCount, hiddenCount, filters) {
        // In vista mensile si contano solo le visite del mese, non quelle dei giorni dei mesi adiacenti.
        let count = shownCount;
        if (view === 'month') {
            const first = toIso(range.first), last = toIso(range.last);
            count = visits.filter(v => v.date >= first && v.date <= last && matches(v, filters)).length;
        }
        const period = view === 'month' ? 'nel mese' : 'nella settimana';
        statusBox.replaceChildren();
        statusBox.className = 'small text-muted mb-2';
        statusBox.append((count === 1 ? '1 visita ' : count + ' visite ') + period
            + (hiddenCount > 0 ? ' (altre ' + hiddenCount + ' nascoste dai filtri)' : '') + '.');

        // Se il periodo è vuoto, scorciatoia alla prossima visita (con i filtri attuali).
        if (count === 0) {
            const after = toIso(range.to);
            const next = visits.find(v => v.date > after && matches(v, filters));
            if (next) {
                statusBox.append(' ');
                statusBox.append(button('btn btn-link btn-sm p-0 align-baseline',
                    'Vai alla prossima (' + dateShort.format(parseIso(next.date)) + ')',
                    () => { anchor = parseIso(next.date); render(); }));
            }
        }
    }

    // ---------------------------------------------------------------- navigazione

    function goToWeek(day) {
        view = 'week';
        anchor = day;
        for (const input of viewInputs) input.checked = input.value === 'week';
        render();
    }

    function move(direction) {
        anchor = view === 'week'
            ? addDays(anchor, 7 * direction)
            : new Date(anchor.getFullYear(), anchor.getMonth() + direction, 1);
        render();
    }

    $('calendar-prev').addEventListener('click', () => move(-1));
    $('calendar-next').addEventListener('click', () => move(1));
    $('calendar-today').addEventListener('click', () => { anchor = new Date(); render(); });
    for (const input of viewInputs) {
        input.addEventListener('change', () => {
            if (!input.checked) return;
            view = input.value;
            render();
        });
    }

    function syncUrl() {
        const query = new URLSearchParams();
        query.set('view', view);
        query.set('date', toIso(anchor));
        for (const input of regionInputs) if (input.checked) query.append('regionIds', input.value);
        for (const input of filterInputs) if (input.checked) query.append('tagIds', input.value);
        history.replaceState(null, '', location.pathname + '?' + query);
    }

    // ---------------------------------------------------------------- caricamento

    fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(response => {
            if (!response.ok) throw new Error('HTTP ' + response.status);
            return response.json();
        })
        .then(data => {
            tagsById = new Map(data.tags.map(t => [t.id, t]));
            tagOrder = new Map(data.tags.map((t, index) => [t.id, index]));
            tagKinds = data.kinds;
            kindsById = new Map(tagKinds.map(k => [k.id, k]));
            visits = data.visits;
            buildFilters();
            showRegionCounts();
            render();
        })
        .catch(() => {
            statusBox.textContent = 'Impossibile caricare le visite. Ricarica la pagina per riprovare.';
            statusBox.className = 'small text-danger mb-2';
        });
})();
