// Modifica di un supporter: elenco delle visite programmate. Si aggiungono scegliendo la data (obbligatoria)
// e l'ora (facoltativa); delle visite in elenco si può cambiare solo l'ora, oppure rimuoverle.
// Non sono ammesse due visite nella stessa data. L'elenco resta ordinato per data e i nomi dei campi
// (PlannedVisits[i].Date / .Time) vengono rinumerati a ogni modifica, per il model binding.
(() => {
    'use strict';

    const box = document.getElementById('planned-visits');
    if (!box)
        return;
    const list = box.querySelector('.visit-list');
    const empty = box.querySelector('.visit-empty');
    const template = document.getElementById('visit-row-template');
    const dateInput = document.getElementById('new-visit-date');
    const timeInput = document.getElementById('new-visit-time');
    const addButton = document.getElementById('add-visit-button');
    const error = document.getElementById('visit-error');

    const dayFormat = new Intl.DateTimeFormat('it-IT', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    // "2026-12-11" -> data locale, senza spostamenti dovuti al fuso orario.
    const parseDay = iso => {
        const [y, m, d] = iso.split('-').map(Number);
        return new Date(y, m - 1, d);
    };

    const rows = () => Array.from(list.querySelectorAll('.visit-row'));

    const renumber = () => {
        rows().forEach((row, i) => {
            row.querySelector('.visit-date').name = `PlannedVisits[${i}].Date`;
            const time = row.querySelector('.visit-time');
            time.name = `PlannedVisits[${i}].Time`;
            time.id = `visit-time-${i}`;
            row.querySelector('label').htmlFor = time.id;
        });
        empty.hidden = rows().length > 0;
    };

    const showError = text => { error.textContent = text || ''; };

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

        const row = template.content.firstElementChild.cloneNode(true);
        row.dataset.date = date;
        row.querySelector('.visit-date').value = date;
        row.querySelector('.visit-day').textContent = dayFormat.format(parseDay(date));
        row.querySelector('.visit-time').value = timeInput.value;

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

    // Una data scelta ma non aggiunta andrebbe persa salvando: si chiede di aggiungerla o di svuotare il campo.
    box.closest('form').addEventListener('submit', e => {
        if (!dateInput.value)
            return;
        e.preventDefault();
        e.stopImmediatePropagation();
        showError('Hai scelto una data senza aggiungerla: premi "Aggiungi visita" oppure svuota il campo.');
        dateInput.scrollIntoView({ behavior: 'smooth', block: 'center' });
        dateInput.focus({ preventScroll: true });
    });

    renumber();
})();
