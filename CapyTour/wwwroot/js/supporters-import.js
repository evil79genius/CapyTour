// Caricamento massivo dei sostenitori da XLSX: invio del file, avanzamento e riepilogo finale.
// L'importazione avviene sul server in background: qui se ne segue lo stato, ritrovandola anche ricaricando la pagina
// (l'identificativo resta in sessionStorage finché non si chiude il riepilogo).
// I contenuti sono costruiti con textContent: i dati del file non vengono mai interpretati come HTML.
(function () {
    'use strict';

    const script = document.currentScript;
    const importUrl = script.dataset.importUrl;
    const statusUrl = script.dataset.statusUrl;
    const maxSize = Number(script.dataset.maxSize);

    const STORAGE_KEY = 'capytour-supporters-import';
    const POLL_MS = 1000;
    const RETRY_MS = 5000;

    const $ = id => document.getElementById(id);
    const modalElement = $('import-modal');
    const modal = bootstrap.Modal.getOrCreateInstance(modalElement);
    const form = $('import-form');
    const fileInput = $('import-file');
    const submitButton = $('import-submit');
    const errorBox = $('import-error');
    const progress = $('import-progress');
    const progressTrack = progress.querySelector('.progress');
    const progressBar = progress.querySelector('.progress-bar');
    const statusBox = $('import-status');
    const result = $('import-result');
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]').value;

    let finished = null; // stato finale mostrato nel riepilogo

    function show(section) {
        form.hidden = section !== 'form';
        submitButton.hidden = section !== 'form';
        progress.hidden = section !== 'progress';
        result.hidden = section !== 'result';
    }

    function showError(message) {
        errorBox.textContent = message || '';
        errorBox.hidden = !message;
    }

    function showProgress(status) {
        const percent = status.total ? Math.round(status.processed * 100 / status.total) : 0;
        progressBar.style.width = percent + '%';
        progressTrack.setAttribute('aria-valuenow', percent);
        statusBox.textContent = `Righe elaborate: ${status.processed} di ${status.total}.`;
        show('progress');
    }

    function showResult(status) {
        finished = status;
        $('import-interrupted').textContent = status.error || '';
        $('import-interrupted').hidden = !status.error;
        $('import-count-imported').textContent = status.imported;
        $('import-count-warnings').textContent = status.withWarnings;
        $('import-count-skipped').textContent = status.skipped;

        $('import-log').hidden = status.log.length === 0;
        $('import-log-count').textContent = status.log.length;
        $('import-log-body').replaceChildren(...status.log.map(entry => {
            const row = document.createElement('tr');
            const outcome = entry.skipped === null ? 'Intestazioni' : entry.skipped ? 'Saltata' : 'Importata';
            for (const text of [entry.row, outcome, entry.message]) {
                const cell = document.createElement('td');
                cell.textContent = text;
                row.append(cell);
            }
            row.lastChild.classList.add('text-break');
            if (entry.skipped) row.className = 'table-danger';
            return row;
        }));
        show('result');
        modal.show();
    }

    function reset() {
        sessionStorage.removeItem(STORAGE_KEY);
        finished = null;
        form.reset();
        showError('');
        show('form');
    }

    async function poll(id) {
        let delay = POLL_MS;
        try {
            const response = await fetch(statusUrl + '?id=' + encodeURIComponent(id), {
                headers: { 'Accept': 'application/json' },
                credentials: 'same-origin'
            });
            if (response.status === 404) {
                reset();
                showError('Lo stato dell\'importazione non è più disponibile (il server è stato riavviato?). '
                    + 'Controlla nell\'elenco quali sostenitori sono stati inseriti prima di riprovare.');
                modal.show();
                return;
            }
            if (!response.ok) throw new Error('HTTP ' + response.status);
            const status = await response.json();
            if (status.completed) {
                showResult(status);
                return;
            }
            showProgress(status);
        } catch {
            // Rete assente per un momento: l'importazione prosegue sul server, si riprova.
            statusBox.textContent = 'Connessione al server non riuscita, nuovo tentativo tra poco…';
            delay = RETRY_MS;
        }
        setTimeout(() => poll(id), delay);
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        const file = fileInput.files[0];
        if (!file) return;
        if (file.size > maxSize) {
            showError(`Il file non può superare ${maxSize / 1024 / 1024} MB.`);
            return;
        }

        showError('');
        submitButton.disabled = true;
        try {
            const body = new FormData();
            body.append('__RequestVerificationToken', antiforgeryToken);
            body.append('file', file);
            const response = await fetch(importUrl, { method: 'POST', body, credentials: 'same-origin' });
            const data = await response.json().catch(() => null);
            if (!response.ok || !data) {
                showError((data && data.error) || 'Caricamento non riuscito. Ricarica la pagina e riprova.');
                return;
            }
            sessionStorage.setItem(STORAGE_KEY, data.id);
            showProgress(data);
            poll(data.id);
        } catch {
            showError('Caricamento non riuscito: controlla la connessione e che il file non sia stato modificato, poi sceglilo di nuovo.');
        } finally {
            submitButton.disabled = false;
        }
    });

    modalElement.addEventListener('hidden.bs.modal', () => {
        if (finished) {
            const changed = finished.imported + finished.withWarnings > 0;
            reset();
            // Elenco, mappa e filtri (con i nuovi tag e regioni) vanno riletti.
            if (changed) location.reload();
        } else if (!form.hidden) {
            showError('');
        }
    });

    const pending = sessionStorage.getItem(STORAGE_KEY);
    if (pending) {
        statusBox.textContent = 'Lettura dello stato dell\'importazione…';
        show('progress');
        poll(pending);
    }
})();
