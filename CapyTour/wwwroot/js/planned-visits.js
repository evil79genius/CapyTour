// Modifica di un supporter: elenco delle visite programmate. Si aggiungono scegliendo la data (obbligatoria)
// e l'ora (facoltativa); delle visite in elenco si può cambiare solo l'ora, oppure rimuoverle.
// Non sono ammesse due visite nella stessa data. Una visita può essere segnata come evento pubblico:
// solo allora compaiono titolo (obbligatorio), link e descrizione.
// L'elenco resta ordinato per data e i nomi dei campi (PlannedVisits[i].Campo, dall'attributo data-field)
// vengono rinumerati a ogni modifica, per il model binding.
(() => {
    'use strict';

    const box = document.getElementById('planned-visits');
    if (!box)
        return;
    const form = box.closest('form');
    const list = box.querySelector('.visit-list');
    const empty = box.querySelector('.visit-empty');
    const template = document.getElementById('visit-row-template');
    const dateInput = document.getElementById('new-visit-date');
    const timeInput = document.getElementById('new-visit-time');
    const addButton = document.getElementById('add-visit-button');
    const error = document.getElementById('visit-error');

    const URL_PATTERN = /^https?:\/\/[^\s/?#]+\S*$/i;

    const dayFormat = new Intl.DateTimeFormat('it-IT', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    // "2026-12-11" -> data locale, senza spostamenti dovuti al fuso orario.
    const parseDay = iso => {
        const [y, m, d] = iso.split('-').map(Number);
        return new Date(y, m - 1, d);
    };

    const rows = () => Array.from(list.querySelectorAll('.visit-row'));
    const field = (row, name) => row.querySelector(`[data-field="${name}"]`);

    const renumber = () => {
        rows().forEach((row, i) => {
            for (const input of row.querySelectorAll('[data-field]')) {
                input.name = `PlannedVisits[${i}].${input.dataset.field}`;
                input.id = `visit-${i}-${input.dataset.field}`;
            }
            for (const label of row.querySelectorAll('[data-label-for]'))
                label.htmlFor = `visit-${i}-${label.dataset.labelFor}`;
        });
        empty.hidden = rows().length > 0;
    };

    const showError = text => { error.textContent = text || ''; };

    const setRowError = (row, name, text) => {
        const span = row.querySelector(`[data-error-for="${name}"]`);
        if (span)
            span.textContent = text || '';
    };

    const add = () => {
        const date = dateInput.value;
        if (!date) {
            showError('Scegli la data della visita.');
            dateInput.focus();
            return;
        }
        if (rows().some(r => r.dataset.date === date)) {
            showError('È già programmata una visita in questa data.');
            dateInput.focus();
            return;
        }
        showError('');

        const row = template.content.querySelector('.visit-row').cloneNode(true);
        row.dataset.date = date;
        field(row, 'Date').value = date;
        row.querySelector('.visit-day').textContent = dayFormat.format(parseDay(date));
        field(row, 'Time').value = timeInput.value;

        // Inserimento in ordine di data (le date ISO si confrontano come stringhe).
        const next = rows().find(r => r.dataset.date > date);
        list.insertBefore(row, next || empty);
        renumber();

        dateInput.value = '';
        timeInput.value = '';
    };

    addButton.addEventListener('click', add);
    // Invio nei campi della nuova visita la aggiunge invece di salvare il form.
    for (const input of [dateInput, timeInput]) {
        input.addEventListener('keydown', e => {
            if (e.key === 'Enter') {
                e.preventDefault();
                add();
            }
        });
        input.addEventListener('input', () => showError(''));
    }

    list.addEventListener('click', e => {
        const button = e.target.closest('.visit-remove');
        if (!button)
            return;
        button.closest('.visit-row').remove();
        renumber();
    });

    // Interruttore "Evento pubblico": mostra o nasconde titolo, link e descrizione.
    list.addEventListener('change', e => {
        if (!e.target.classList.contains('visit-public'))
            return;
        const row = e.target.closest('.visit-row');
        const details = row.querySelector('.visit-event');
        details.hidden = !e.target.checked;
        if (e.target.checked)
            field(row, 'Title').focus();
    });

    list.addEventListener('input', e => {
        const name = e.target.dataset.field;
        if (name)
            setRowError(e.target.closest('.visit-row'), name, '');
    });

    // Controlli prima del salvataggio (ripetuti comunque dal server).
    form.addEventListener('submit', e => {
        let invalid = null;

        // Una data scelta ma non aggiunta andrebbe persa salvando: si chiede di aggiungerla o di svuotare il campo.
        if (dateInput.value) {
            showError('Hai scelto una data senza aggiungerla: premi "Aggiungi visita" oppure svuota il campo.');
            invalid = dateInput;
        }

        for (const row of rows()) {
            if (!field(row, 'IsPublicEvent').checked)
                continue;
            const title = field(row, 'Title');
            if (!title.value.trim()) {
                setRowError(row, 'Title', 'Il titolo è obbligatorio per un evento pubblico.');
                invalid ??= title;
            }
            const url = field(row, 'Url');
            if (url.value.trim() && !URL_PATTERN.test(url.value.trim())) {
                setRowError(row, 'Url', 'Indica un indirizzo http:// o https:// valido.');
                invalid ??= url;
            }
        }

        if (!invalid)
            return;
        e.preventDefault();
        e.stopImmediatePropagation();
        invalid.scrollIntoView({ behavior: 'smooth', block: 'center' });
        invalid.focus({ preventScroll: true });
    });

    renumber();
})();
