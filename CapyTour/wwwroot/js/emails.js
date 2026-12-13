// Email: elenco delle conversazioni, dalla più recente (data del messaggio più recente), filtrato nel browser.
// - L'interruttore "Solo email senza sostenitore" (attivo all'inizio) mostra le conversazioni con email da
//   associare; disattivandolo compaiono gli altri filtri, gli stessi della gestione sostenitori, che valgono
//   per i sostenitori associati alla conversazione (ne basta uno), più quello delle email non lette.
// - Filtri e pagina sono riportati nell'indirizzo, così tornando da una conversazione si ritrova la stessa ricerca.
// I contenuti sono costruiti con textContent: i dati delle email non vengono mai interpretati come HTML.
(() => {
    'use strict';

    const script = document.currentScript;
    const dataUrl = script.dataset.dataUrl;
    const conversationUrl = script.dataset.conversationUrl;

    const $ = id => document.getElementById(id);
    const form = $('email-search-form');
    const unassignedInput = $('Unassigned');
    const unreadInput = $('UnreadEmails');
    const filtersBox = $('supporter-filters');
    const resetLink = $('email-search-reset');
    const pageSizeInput = $('page-size');
    const summaryBox = $('results-summary');
    const list = $('conversation-list');
    const pager = $('results-pager');
    const { simplify } = CapySupporterFilter;
    const filter = CapySupporterFilter.create(filtersBox.querySelector('.js-supporter-filter'), () => apply());

    const initialParams = new URLSearchParams(location.search);
    let page = Math.max(1, Number.parseInt(initialParams.get('page'), 10) || 1);
    const initialSize = initialParams.get('size');
    if (initialSize && Array.from(pageSizeInput.options).some(o => o.value === initialSize))
        pageSizeInput.value = initialSize;

    let conversations = [];
    let supportersById = new Map();
    let loaded = false;

    // ---------------------------------------------------------------- utilità

    const el = (tag, className, text) => {
        const node = document.createElement(tag);
        if (className)
            node.className = className;
        if (text !== undefined && text !== null)
            node.textContent = text;
        return node;
    };

    const timeFormat = new Intl.DateTimeFormat('it-IT', { timeStyle: 'short' });
    const dayFormat = new Intl.DateTimeFormat('it-IT', { day: 'numeric', month: 'short' });
    const fullFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short' });
    const longFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'full', timeStyle: 'short' });

    // Oggi: solo l'ora; quest'anno: giorno e mese; altrimenti la data completa.
    const formatDate = date => {
        const now = new Date();
        if (date.toDateString() === now.toDateString())
            return timeFormat.format(date);
        if (date.getFullYear() === now.getFullYear())
            return dayFormat.format(date);
        return fullFormat.format(date);
    };

    const returnUrl = () => location.pathname + location.search;

    const conversationHref = c =>
        `${conversationUrl}/${c.id}?returnUrl=${encodeURIComponent(returnUrl())}`;

    // ---------------------------------------------------------------- filtri

    const matches = (c, f) => {
        if (unassignedInput.checked)
            return c.unassignedCount > 0;
        const supporters = c.supporterIds.map(id => supportersById.get(id)).filter(Boolean);
        if (filter.hasSupporterCriteria(f) && !supporters.some(s => filter.matchesSupporter(s, f)))
            return false;
        if (f.terms.length > 0 && !filter.matchesText(c.searchText + ' ' + supporters.map(s => s.searchText).join(' '), f))
            return false;
        if (unreadInput.checked && c.unreadCount === 0)
            return false;
        return true;
    };

    const hasFilters = f => !unassignedInput.checked && (f.terms.length > 0 || filter.hasSupporterCriteria(f) || unreadInput.checked);

    function apply({ keepPage } = {}) {
        filtersBox.hidden = unassignedInput.checked;
        const f = filter.read();
        resetLink.hidden = !hasFilters(f);
        if (!keepPage)
            page = 1;
        if (!loaded) {
            syncUrl();
            return;
        }
        render(conversations.filter(c => matches(c, f)), f);
    }

    // ---------------------------------------------------------------- elenco

    const render = (visible, f) => {
        const size = Number(pageSizeInput.value) || 25;
        const pages = Math.max(1, Math.ceil(visible.length / size));
        page = Math.min(Math.max(1, page), pages);
        const first = (page - 1) * size;
        const shown = visible.slice(first, first + size);

        list.replaceChildren(...shown.map(row));
        if (shown.length === 0) {
            list.append(el('div', 'list-group-item text-muted', unassignedInput.checked
                ? 'Non ci sono email senza sostenitore.'
                : 'Nessuna conversazione corrisponde ai filtri.'));
        }

        const what = unassignedInput.checked ? ' con email senza sostenitore' : hasFilters(f) ? ' corrispondono ai filtri' : ' in totale';
        const count = visible.length === 1 ? '1 conversazione' : `${visible.length} conversazioni`;
        summaryBox.textContent = visible.length === 0
            ? ''
            : count + what + (pages > 1 ? ` (${first + 1}–${first + shown.length} in questa pagina).` : '.');
        summaryBox.className = 'small text-muted';

        renderPager(pages);
        syncUrl();
    };

    const row = c => {
        const a = el('a', 'list-group-item list-group-item-action d-flex align-items-center gap-3 px-3 py-2 conversation-item'
            + (c.unreadCount > 0 ? ' email-unread' : ''));
        a.href = conversationHref(c);

        const direction = el('span', 'email-direction ' + (c.latestIncoming ? 'email-direction-in' : 'email-direction-out'));
        direction.title = c.latestIncoming ? 'Ultimo messaggio ricevuto' : 'Ultimo messaggio inviato';
        direction.innerHTML = c.latestIncoming
            ? '<svg viewBox="0 0 16 16" width="16" height="16" fill="currentColor" aria-hidden="true"><path fill-rule="evenodd" d="M2 13.5a.5.5 0 0 0 .5.5h6a.5.5 0 0 0 0-1H3.707L13.854 2.854a.5.5 0 0 0-.708-.708L3 12.293V7.5a.5.5 0 0 0-1 0z" /></svg>'
            : '<svg viewBox="0 0 16 16" width="16" height="16" fill="currentColor" aria-hidden="true"><path fill-rule="evenodd" d="M14 2.5a.5.5 0 0 0-.5-.5h-6a.5.5 0 0 0 0 1h4.793L2.146 13.146a.5.5 0 0 0 .708.708L13 3.707V8.5a.5.5 0 0 0 1 0z" /></svg>';
        direction.append(el('span', 'visually-hidden', direction.title));
        a.append(direction);

        const main = el('div', 'flex-grow-1 conversation-main');
        const top = el('div', 'd-flex align-items-center gap-2');
        top.append(el('span', 'conversation-correspondents text-truncate', c.correspondents.join(', ') || '(nessun corrispondente)'));
        if (c.count > 1) {
            const count = el('span', 'text-muted small', String(c.count));
            count.title = `${c.count} messaggi`;
            top.append(count);
        }
        if (c.unreadCount > 0) {
            const unread = el('span', 'badge rounded-pill text-bg-primary', String(c.unreadCount));
            unread.title = c.unreadCount === 1 ? '1 email non letta' : `${c.unreadCount} email non lette`;
            top.append(unread);
        }
        main.append(top);

        const bottom = el('div', 'd-flex align-items-center gap-2 small');
        bottom.append(el('span', 'email-subject text-truncate', c.subject || '(senza oggetto)'));
        main.append(bottom);

        const tags = el('div', 'd-flex flex-wrap gap-1 mt-1');
        for (const id of c.supporterIds) {
            const supporter = supportersById.get(id);
            if (supporter)
                tags.append(el('span', 'badge text-bg-secondary fw-normal', supporter.name));
        }
        if (c.unassignedCount > 0) {
            const label = c.unassignedCount === c.count
                ? 'senza sostenitore'
                : c.unassignedCount === 1 ? '1 email senza sostenitore' : `${c.unassignedCount} email senza sostenitore`;
            tags.append(el('span', 'badge text-bg-warning fw-normal', label));
        }
        main.append(tags);
        a.append(main);

        if (c.hasAttachments) {
            const icon = el('span', 'email-attachment-icon');
            icon.title = 'Con allegati';
            icon.innerHTML = '<svg viewBox="0 0 16 16" width="16" height="16" fill="currentColor" aria-hidden="true"><path d="M4.5 3a2.5 2.5 0 0 1 5 0v9a1.5 1.5 0 0 1-3 0V5a.5.5 0 0 1 1 0v7a.5.5 0 0 0 1 0V3a1.5 1.5 0 1 0-3 0v9a2.5 2.5 0 0 0 5 0V5a.5.5 0 0 1 1 0v7a3.5 3.5 0 1 1-7 0z" /></svg>';
            icon.append(el('span', 'visually-hidden', 'Con allegati'));
            a.append(icon);
        }

        const date = new Date(c.date);
        const time = el('time', 'email-date text-muted small text-nowrap', formatDate(date));
        time.dateTime = c.date;
        time.title = longFormat.format(date);
        a.append(time);
        return a;
    };

    const renderPager = pages => {
        pager.replaceChildren();
        if (pages <= 1)
            return;

        const item = (label, target, { active = false, disabled = false, ariaLabel = null } = {}) => {
            const li = el('li', 'page-item' + (active ? ' active' : '') + (disabled ? ' disabled' : ''));
            const button = el('button', 'page-link', label);
            button.type = 'button';
            if (ariaLabel)
                button.setAttribute('aria-label', ariaLabel);
            if (active)
                button.setAttribute('aria-current', 'page');
            if (disabled || active) {
                button.disabled = true;
            } else {
                button.addEventListener('click', () => {
                    page = target;
                    apply({ keepPage: true });
                    list.scrollIntoView({ behavior: 'smooth', block: 'start' });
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
            if (from > 2)
                gap();
        }
        for (let p = from; p <= to; p++)
            item(String(p), p, { active: p === page });
        if (to < pages) {
            if (to < pages - 1)
                gap();
            item(String(pages), pages);
        }
        item('›', page + 1, { disabled: page === pages, ariaLabel: 'Pagina successiva' });
    };

    // ---------------------------------------------------------------- indirizzo della pagina

    const syncUrl = () => {
        const params = new URLSearchParams();
        if (!unassignedInput.checked) {
            params.set('unassigned', 'false');
            filter.toParams(params);
            if (unreadInput.checked)
                params.set('unreadEmails', 'true');
        }
        if (page > 1)
            params.set('page', String(page));
        if (pageSizeInput.value !== '25')
            params.set('size', pageSizeInput.value);
        const query = params.toString();
        history.replaceState(null, '', location.pathname + (query ? '?' + query : ''));
    };

    // ---------------------------------------------------------------- eventi

    form.addEventListener('submit', event => {
        event.preventDefault();
        apply();
    });
    unassignedInput.addEventListener('change', () => apply());
    unreadInput.addEventListener('change', () => apply());
    pageSizeInput.addEventListener('change', () => apply());
    resetLink.addEventListener('click', event => {
        event.preventDefault();
        filter.reset();
        unreadInput.checked = false;
        apply();
    });

    // ---------------------------------------------------------------- caricamento

    apply({ keepPage: true });
    fetch(dataUrl, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(response => {
            if (!response.ok)
                throw new Error('HTTP ' + response.status);
            return response.json();
        })
        .then(data => {
            const tagsById = new Map(data.tags.map(t => [t.id, t]));
            const regionsById = new Map(data.regions.map(r => [r.id, r]));
            supportersById = new Map(data.supporters.map(s => [s.id, {
                ...s,
                searchText: simplify([
                    s.name, s.email, s.phone, s.url, s.otherOffer, s.address,
                    regionsById.get(s.regionId)?.name, ...s.tagIds.map(id => tagsById.get(id)?.name)
                ].filter(Boolean).join(' ')),
            }]));
            conversations = data.conversations.map(c => ({
                ...c,
                searchText: simplify(c.search + ' ' + c.correspondents.join(' ')),
            }));
            loaded = true;
            apply({ keepPage: true });
        })
        .catch(() => {
            summaryBox.textContent = 'Impossibile caricare le email. Ricarica la pagina per riprovare.';
            summaryBox.className = 'small text-danger';
        });
})();
