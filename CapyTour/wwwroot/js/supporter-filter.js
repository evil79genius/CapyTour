// Campi di ricerca dei sostenitori (_SupporterFilterFields.cshtml), con gli stessi criteri della gestione
// sostenitori: testo, regioni (basta una), tag (nello stesso gruppo basta uno, tra gruppi diversi tutti),
// periodo e presenza della visita programmata o di eventi pubblici, assenza di posizione.
// CapySupporterFilter.create(root, onChange) restituisce le funzioni per leggere, applicare e azzerare i filtri.
window.CapySupporterFilter = (() => {
    'use strict';

    const TEXT_DEBOUNCE_MS = 200;

    // Minuscole e senza accenti, per una ricerca tollerante.
    const simplify = value => String(value || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

    const create = (root, onChange) => {
        const q = root.querySelector('.js-filter-q');
        const visitFrom = root.querySelector('.js-filter-visit-from');
        const visitTo = root.querySelector('.js-filter-visit-to');
        const hasVisit = root.querySelector('.js-filter-has-visit');
        const hasPublicEvent = root.querySelector('.js-filter-has-public-event');
        const unlocated = root.querySelector('.js-filter-unlocated');
        const regionBox = root.querySelector('.js-region-box');
        const regionSummary = root.querySelector('.js-region-summary');
        const regionClear = root.querySelector('.js-region-clear');
        const regionInputs = Array.from(root.querySelectorAll('.js-region-filter'));
        const tagInputs = Array.from(root.querySelectorAll('.js-tag-filter'));

        // Testo del menu chiuso: tutte, i nomi scelti, oppure i primi nomi e quante altre.
        const updateRegionSummary = () => {
            if (!regionSummary)
                return;
            const names = regionInputs.filter(i => i.checked).map(i => i.dataset.name);
            regionSummary.textContent = names.length === 0
                ? 'Tutte le regioni'
                : names.length <= 3
                    ? names.join(', ')
                    : names.slice(0, 2).join(', ') + ' e altre ' + (names.length - 2);
            regionSummary.closest('button').title = names.join(', ');
        };

        const read = () => {
            const groups = new Map();
            for (const input of tagInputs) {
                if (!input.checked)
                    continue;
                const kind = input.dataset.kind;
                if (!groups.has(kind))
                    groups.set(kind, new Set());
                groups.get(kind).add(Number(input.value));
            }
            // Senza posizione non c'è regione: le regioni scelte restano selezionate ma sono ignorate.
            const regions = unlocated.checked
                ? new Set()
                : new Set(regionInputs.filter(i => i.checked).map(i => Number(i.value)));
            return {
                terms: simplify(q.value).split(/\s+/).filter(Boolean),
                regions,
                tagGroups: Array.from(groups.values()),
                visitFrom: visitFrom.value || null,
                visitTo: visitTo.value || null,
                hasVisit: hasVisit.checked,
                hasPublicEvent: hasPublicEvent.checked,
                unlocated: unlocated.checked,
            };
        };

        // Indica se è attivo un criterio sui dati del sostenitore (testo escluso).
        const hasSupporterCriteria = f =>
            f.regions.size > 0 || f.tagGroups.length > 0 || !!f.visitFrom || !!f.visitTo || f.hasVisit || f.hasPublicEvent || f.unlocated;

        // Criteri sui dati del sostenitore (testo escluso): { regionId, tagIds, plannedVisits, located }.
        const matchesSupporter = (s, f) => {
            if (f.regions.size > 0 && !f.regions.has(s.regionId))
                return false;
            if (!f.tagGroups.every(group => s.tagIds.some(id => group.has(id))))
                return false;
            if (f.unlocated && s.located)
                return false;
            if (f.hasVisit && s.plannedVisits.length === 0)
                return false;
            if (f.hasPublicEvent && !s.plannedVisits.some(v => v.isPublicEvent))
                return false;
            // Periodo: basta una visita che vi cada. Le date ISO "aaaa-mm-gg" si confrontano correttamente come stringhe.
            if ((f.visitFrom || f.visitTo) && !s.plannedVisits.some(v =>
                (!f.visitFrom || v.date >= f.visitFrom) && (!f.visitTo || v.date <= f.visitTo)))
                return false;
            return true;
        };

        const matchesText = (searchText, f) => f.terms.every(term => searchText.includes(term));

        const reset = () => {
            q.value = '';
            visitFrom.value = '';
            visitTo.value = '';
            hasVisit.checked = false;
            hasPublicEvent.checked = false;
            unlocated.checked = false;
            for (const input of [...regionInputs, ...tagInputs])
                input.checked = false;
            updateRegionSummary();
            if (regionBox)
                regionBox.hidden = false;
        };

        // Riporta i filtri nei parametri dell'indirizzo, con i nomi letti dal server.
        const toParams = params => {
            const text = q.value.trim();
            if (text)
                params.set('q', text);
            for (const input of regionInputs)
                if (input.checked)
                    params.append('regionIds', input.value);
            for (const input of tagInputs)
                if (input.checked)
                    params.append('tagIds', input.value);
            if (visitFrom.value)
                params.set('visitFrom', visitFrom.value);
            if (visitTo.value)
                params.set('visitTo', visitTo.value);
            if (hasVisit.checked)
                params.set('hasVisit', 'true');
            if (hasPublicEvent.checked)
                params.set('hasPublicEvent', 'true');
            if (unlocated.checked)
                params.set('unlocated', 'true');
        };

        const changed = () => {
            if (regionBox)
                regionBox.hidden = unlocated.checked;
            onChange?.();
        };

        let textTimer = 0;
        q.addEventListener('input', () => {
            clearTimeout(textTimer);
            textTimer = setTimeout(changed, TEXT_DEBOUNCE_MS);
        });
        // Invio nel campo di testo: niente invio del form (la ricerca è già aggiornata).
        q.addEventListener('keydown', event => {
            if (event.key === 'Enter')
                event.preventDefault();
        });
        for (const input of [visitFrom, visitTo, hasVisit, hasPublicEvent, unlocated, ...tagInputs])
            input.addEventListener('change', changed);
        for (const input of regionInputs) {
            input.addEventListener('change', () => {
                updateRegionSummary();
                changed();
            });
        }
        regionClear?.addEventListener('click', () => {
            for (const input of regionInputs)
                input.checked = false;
            updateRegionSummary();
            changed();
        });

        updateRegionSummary();
        return { read, hasSupporterCriteria, matchesSupporter, matchesText, reset, toParams, focus: () => q.focus() };
    };

    return { create, simplify };
})();
