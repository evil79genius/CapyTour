// Home: calendario mensile (settimane da lunedì a domenica) degli eventi pubblici, visibile a tutti.
// - Gli eventi del periodo mostrato si caricano dal server a ogni cambio di mese; nello stesso giorno arrivano
//   già ordinati: prima quelli senza ora, poi per ora.
// - Clic su un evento: modale con titolo, data e ora, descrizione e link dell'evento, poi nome, indirizzo
//   e mappa del sostenitore che lo ospita.
// - Il menu delle regioni limita gli eventi a quelli dei sostenitori di una sola regione (nessuna scelta: tutte).
// - Il mese mostrato e la regione sono riportati nell'indirizzo della pagina (?month=aaaa-mm&regionId=n), così si può condividere.
// I contenuti sono costruiti con textContent: i dati inseriti dagli utenti non vengono mai interpretati come HTML.
(function () {
    'use strict';

    const script = document.currentScript;
    const eventsUrl = script.dataset.eventsUrl;
    const eventUrl = script.dataset.eventUrl;

    const MONTH_VISIBLE_PER_DAY = 4;

    const $ = id => document.getElementById(id);
    const calendarBox = $('calendar');
    // La home è personalizzabile: può non contenere il calendario.
    if (!calendarBox) return;
    const titleBox = $('calendar-title');
    const statusBox = $('calendar-status');
    const regionSelect = $('calendar-region');

    // ---------------------------------------------------------------- date

    const pad = n => String(n).padStart(2, '0');
    const toIso = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
    function parseIso(value) {
        const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value || '');
        if (!match) return null;
        const d = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
        return Number.isNaN(d.getTime()) ? null : d;
    }
    function parseMonth(value) {
        const match = /^(\d{4})-(\d{2})$/.exec(value || '');
        return match ? new Date(Number(match[1]), Number(match[2]) - 1, 1) : null;
    }
    const addDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
    const startOfWeek = d => addDays(d, -((d.getDay() + 6) % 7)); // lunedì
    const startOfMonth = d => new Date(d.getFullYear(), d.getMonth(), 1);
    const todayIso = () => toIso(new Date());

    const monthTitle = new Intl.DateTimeFormat('it-IT', { month: 'long', year: 'numeric' });
    const dayLong = new Intl.DateTimeFormat('it-IT', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    const weekdayShort = new Intl.DateTimeFormat('it-IT', { weekday: 'short' });
    const dateShort = new Intl.DateTimeFormat('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric' });

    const capitalize = text => text.charAt(0).toUpperCase() + text.slice(1);

    // ---------------------------------------------------------------- stato

    const initialParams = new URLSearchParams(location.search);
    let month = parseMonth(initialParams.get('month')) || startOfMonth(new Date());
    regionSelect.value = initialParams.get('regionId') || '';
    if (regionSelect.selectedIndex < 0) regionSelect.value = ''; // regione inesistente
    let loadAbort = null;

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

    // ---------------------------------------------------------------- disegno

    function eventItem(event) {
        const item = button('vc-event vc-event-button', null, () => openEvent(event));
        const name = el('span', 'vc-event-name');
        if (event.time) {
            name.append(el('span', 'vc-event-time', event.time));
            name.append(' ');
        }
        name.append(el('span', 'vc-event-name-text', event.title));
        item.append(name);
        item.title = event.time ? event.time + ' ' + event.title : event.title;
        return item;
    }

    function dayCell(day, byDay, outside) {
        const iso = toIso(day);
        const dayEvents = byDay.get(iso) || [];
        const cell = el('div', 'vc-day' + (outside ? ' vc-outside' : '') + (iso === todayIso() ? ' vc-today' : ''));
        cell.setAttribute('role', 'gridcell');
        cell.setAttribute('aria-label', dayLong.format(day) + (dayEvents.length
            ? ', ' + dayEvents.length + (dayEvents.length === 1 ? ' evento' : ' eventi') : ''));

        const head = el('div', 'vc-day-head');
        head.append(el('span', 'vc-day-number', String(day.getDate())));
        cell.append(head);

        // Oltre il limite gli eventi restano nella cella, nascosti, e un pulsante li mostra.
        dayEvents.forEach((event, index) => {
            const item = eventItem(event);
            if (index >= MONTH_VISIBLE_PER_DAY) item.hidden = true;
            cell.append(item);
        });
        const more = dayEvents.length - MONTH_VISIBLE_PER_DAY;
        if (more > 0) {
            const moreButton = button('btn btn-link btn-sm p-0 vc-more', '+' + more + (more === 1 ? ' altro' : ' altri'), () => {
                for (const item of cell.querySelectorAll('.vc-event')) item.hidden = false;
                moreButton.remove();
            });
            cell.append(moreButton);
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
        const last = new Date(month.getFullYear(), month.getMonth() + 1, 0);
        return { from: startOfWeek(month), to: addDays(startOfWeek(last), 6), first: month, last };
    }

    function render(events, nextDate) {
        const range = periodRange();
        const byDay = new Map();
        for (const e of events) {
            if (!byDay.has(e.date)) byDay.set(e.date, []);
            byDay.get(e.date).push(e);
        }

        calendarBox.replaceChildren();
        calendarBox.setAttribute('role', 'grid');
        calendarBox.append(weekdayHeader());
        for (let weekStart = range.from; weekStart <= range.to; weekStart = addDays(weekStart, 7)) {
            const row = el('div', 'vc-week');
            row.setAttribute('role', 'row');
            for (let i = 0; i < 7; i++) {
                const day = addDays(weekStart, i);
                row.append(dayCell(day, byDay, day.getMonth() !== month.getMonth()));
            }
            calendarBox.append(row);
        }

        // Si contano solo gli eventi del mese, non quelli dei giorni dei mesi adiacenti.
        const first = toIso(range.first), last = toIso(range.last);
        const count = events.filter(e => e.date >= first && e.date <= last).length;
        statusBox.replaceChildren();
        statusBox.className = 'small text-muted mb-2';
        statusBox.append((count === 0 ? 'Nessun evento' : count === 1 ? '1 evento' : count + ' eventi') + ' nel mese.');

        // Mese vuoto: scorciatoia al prossimo evento.
        if (count === 0 && nextDate) {
            statusBox.append(' ');
            statusBox.append(button('btn btn-link btn-sm p-0 align-baseline',
                'Vai al prossimo (' + dateShort.format(parseIso(nextDate)) + ')',
                () => { month = startOfMonth(parseIso(nextDate)); load(); }));
        }
    }

    // ---------------------------------------------------------------- caricamento

    async function load() {
        const range = periodRange();
        titleBox.textContent = capitalize(monthTitle.format(month));
        syncUrl();

        loadAbort?.abort();
        loadAbort = new AbortController();
        statusBox.className = 'small text-muted mb-2';
        statusBox.textContent = 'Caricamento…';
        try {
            const params = new URLSearchParams({ from: toIso(range.from), to: toIso(range.to) });
            if (regionSelect.value) params.set('regionId', regionSelect.value);
            const response = await fetch(eventsUrl + '?' + params, {
                headers: { 'Accept': 'application/json' },
                signal: loadAbort.signal,
            });
            if (!response.ok) throw new Error('HTTP ' + response.status);
            const data = await response.json();
            render(data.events, data.nextDate);
        } catch (error) {
            if (error.name === 'AbortError') return;
            calendarBox.replaceChildren();
            statusBox.textContent = 'Impossibile caricare gli eventi. Ricarica la pagina per riprovare.';
            statusBox.className = 'small text-danger mb-2';
        }
    }

    function syncUrl() {
        const query = new URLSearchParams(location.search);
        query.set('month', month.getFullYear() + '-' + pad(month.getMonth() + 1));
        if (regionSelect.value) query.set('regionId', regionSelect.value);
        else query.delete('regionId');
        history.replaceState(null, '', location.pathname + '?' + query);
    }

    function move(direction) {
        month = new Date(month.getFullYear(), month.getMonth() + direction, 1);
        load();
    }

    $('calendar-prev').addEventListener('click', () => move(-1));
    $('calendar-next').addEventListener('click', () => move(1));
    $('calendar-today').addEventListener('click', () => { month = startOfMonth(new Date()); load(); });
    regionSelect.addEventListener('change', load);

    // ---------------------------------------------------------------- dettaglio dell'evento

    const modalElement = $('eventModal');
    const modal = bootstrap.Modal.getOrCreateInstance(modalElement);
    const modalTitle = $('event-modal-title');
    const modalStatus = $('event-status');
    const details = $('event-details');
    const whenBox = $('event-when');
    const descriptionBox = $('event-description');
    const linkBox = $('event-link');
    const link = linkBox.querySelector('a');
    const supporterBox = $('event-supporter');
    const addressBox = $('event-address');
    const mapBox = $('event-map-box');

    let map = null;
    let marker = null;
    let mapPoint = null; // posizione da mostrare quando la modale è visibile (Leaflet ha bisogno delle dimensioni)
    let detailAbort = null;

    const isHttpUrl = value => /^https?:\/\//i.test(value || '');

    function showMap() {
        if (!mapPoint || !modalElement.classList.contains('show')) return;
        if (!map) {
            map = L.map('event-map');
            L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
                maxZoom: 19,
                attribution: '&copy; OpenStreetMap',
            }).addTo(map);
        }
        map.invalidateSize();
        map.setView(mapPoint, 15);
        if (marker) marker.setLatLng(mapPoint);
        else marker = L.marker(mapPoint).addTo(map);
    }

    modalElement.addEventListener('shown.bs.modal', showMap);

    async function openEvent(event) {
        detailAbort?.abort();
        detailAbort = new AbortController();
        modalTitle.textContent = event.title;
        details.hidden = true;
        mapPoint = null;
        modalStatus.className = 'text-muted';
        modalStatus.textContent = 'Caricamento…';
        modal.show();

        try {
            const response = await fetch(eventUrl + '/' + encodeURIComponent(event.id), {
                headers: { 'Accept': 'application/json' },
                signal: detailAbort.signal,
            });
            if (!response.ok) throw new Error('HTTP ' + response.status);
            const data = await response.json();

            modalTitle.textContent = data.title;
            whenBox.textContent = capitalize(dayLong.format(parseIso(data.date))) + (data.time ? ', ore ' + data.time : '');
            descriptionBox.textContent = data.description || '';
            descriptionBox.hidden = !data.description;
            if (isHttpUrl(data.url)) {
                link.href = data.url;
                link.textContent = data.url;
                linkBox.hidden = false;
            } else {
                linkBox.hidden = true;
            }
            supporterBox.textContent = data.supporterName;
            addressBox.textContent = data.address || '';
            addressBox.hidden = !data.address;

            const located = data.latitude != null && data.longitude != null;
            mapBox.hidden = !located;
            mapPoint = located ? [data.latitude, data.longitude] : null;

            modalStatus.textContent = '';
            details.hidden = false;
            showMap();
        } catch (error) {
            if (error.name === 'AbortError') return;
            modalStatus.className = 'text-danger';
            modalStatus.textContent = 'Impossibile caricare l\'evento. Riprova tra poco.';
        }
    }

    load();
})();
