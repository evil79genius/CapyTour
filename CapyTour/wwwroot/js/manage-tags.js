// Gestione di tag e tipologie di tag: ogni modifica è inviata subito al server.
// - Nomi di tipologie e tag modificabili sul posto (matita → casella di testo con conferma e annullamento;
//   Invio conferma, Esc annulla).
// - Le tipologie senza tag e i tag mai usati si possono eliminare (cestino, previa conferma).
// - Trascinamento: una sezione intera cambia l'ordine delle tipologie; un tag rilasciato su un'altra sezione
//   ne cambia la tipologia.
// Sezioni e tag aggiunti arrivano dal server già come HTML (_KindSection, _TagItem): gli eventi sono delegati
// al contenitore, così valgono anche per gli elementi aggiunti dopo il caricamento.
(() => {
    'use strict';

    const script = document.currentScript;
    const urls = script.dataset;
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]').value;

    const kindsBox = document.getElementById('tag-kinds');
    const addKindForm = document.getElementById('add-kind-form');
    const messageBox = document.getElementById('manage-tags-message');
    const italianCollator = new Intl.Collator('it', { sensitivity: 'base' });

    // ---------------------------------------------------------------- utilità

    let messageTimer = null;
    function showError(message) {
        messageBox.querySelector('.js-message-text').textContent = message;
        messageBox.hidden = false;
        clearTimeout(messageTimer);
        messageTimer = setTimeout(() => { messageBox.hidden = true; }, 8000);
    }
    messageBox.querySelector('.js-message-close').addEventListener('click', () => { messageBox.hidden = true; });

    // POST con il token antiforgery; restituisce il testo della risposta. Con 400/404 il testo è il messaggio d'errore.
    async function post(url, data) {
        const body = new URLSearchParams(data);
        body.append('__RequestVerificationToken', antiforgeryToken);
        let response;
        try {
            response = await fetch(url, { method: 'POST', body, credentials: 'same-origin' });
        } catch {
            throw new Error('Impossibile contattare il server.');
        }
        const text = await response.text();
        if (response.ok) return text;
        if ((response.status === 400 || response.status === 404) && text) throw new Error(text);
        if (response.status === 401 || response.status === 403) throw new Error('Sessione scaduta o permessi insufficienti: ricarica la pagina.');
        throw new Error('Errore del server (' + response.status + ').');
    }

    function fromHtml(html) {
        const template = document.createElement('template');
        template.innerHTML = html.trim();
        return template.content.firstElementChild;
    }

    const sections = () => Array.from(kindsBox.querySelectorAll(':scope > .tag-kind'));
    const tagsOf = section => Array.from(section.querySelectorAll('.tag-list > .tag-item'));

    // Il cestino della tipologia c'è solo se non ha tag (e non mentre se ne modifica il nome).
    function refreshSection(section) {
        const count = tagsOf(section).length;
        const header = section.querySelector('.card-header .js-inline-edit');
        section.querySelector('.js-delete-kind').hidden = count > 0 || header.classList.contains('editing');
        section.querySelector('.js-empty').hidden = count > 0;
    }

    // Inserisce il tag nell'elenco della sezione, in ordine alfabetico.
    function insertTag(section, item) {
        const list = section.querySelector('.tag-list');
        const name = item.querySelector('.js-display').textContent;
        const next = tagsOf(section).find(other => other !== item
            && italianCollator.compare(other.querySelector('.js-display').textContent, name) > 0);
        list.insertBefore(item, next || null);
    }

    // ---------------------------------------------------------------- modifica dei nomi sul posto

    function startEdit(box) {
        const display = box.querySelector('.js-display');
        const input = box.querySelector('.js-input');
        box.classList.add('editing');
        display.hidden = true;
        input.value = display.textContent;
        input.hidden = false;
        input.size = Math.max(12, input.value.length + 2);
        box.querySelector('.js-edit').hidden = true;
        box.querySelector('.js-confirm').hidden = false;
        box.querySelector('.js-cancel').hidden = false;
        const trash = box.querySelector('.js-delete-kind, .js-delete-tag');
        if (trash) trash.hidden = true;
        // Mentre si scrive l'elemento non si trascina (altrimenti non si potrebbe selezionare il testo).
        box.closest('[draggable]').draggable = false;
        input.focus();
        input.select();
    }

    function endEdit(box) {
        box.classList.remove('editing');
        box.querySelector('.js-display').hidden = false;
        box.querySelector('.js-input').hidden = true;
        box.querySelector('.js-edit').hidden = false;
        box.querySelector('.js-confirm').hidden = true;
        box.querySelector('.js-cancel').hidden = true;
        box.closest('[draggable]').draggable = true;
        if (box.dataset.kind === 'kind') {
            refreshSection(box.closest('.tag-kind'));
        } else {
            const trash = box.querySelector('.js-delete-tag');
            if (trash) trash.hidden = false;
        }
    }

    async function confirmEdit(box) {
        const input = box.querySelector('.js-input');
        const display = box.querySelector('.js-display');
        const value = input.value.trim();
        if (value === display.textContent) {
            endEdit(box);
            return;
        }
        const isKind = box.dataset.kind === 'kind';
        const buttons = box.querySelectorAll('button');
        buttons.forEach(b => b.disabled = true);
        try {
            const result = JSON.parse(await post(isKind ? urls.renameKindUrl : urls.renameTagUrl,
                isKind ? { id: box.dataset.id, description: value } : { id: box.dataset.id, name: value }));
            display.textContent = isKind ? result.description : result.name;
            endEdit(box);
            if (!isKind) {
                const item = box.closest('.tag-item');
                insertTag(item.closest('.tag-kind'), item);
            }
        } catch (error) {
            showError(error.message);
            input.focus();
        } finally {
            buttons.forEach(b => b.disabled = false);
        }
    }

    // ---------------------------------------------------------------- clic e invii (delegati)

    kindsBox.addEventListener('click', async event => {
        const button = event.target.closest('button');
        if (!button) return;
        const box = button.closest('.js-inline-edit');

        if (button.classList.contains('js-edit')) {
            startEdit(box);
        } else if (button.classList.contains('js-confirm')) {
            await confirmEdit(box);
        } else if (button.classList.contains('js-cancel')) {
            endEdit(box);
        } else if (button.classList.contains('js-delete-kind')) {
            const section = button.closest('.tag-kind');
            const name = section.querySelector('.card-header .js-display').textContent;
            if (!confirm(`Eliminare la tipologia «${name}»?`)) return;
            button.disabled = true;
            try {
                await post(urls.deleteKindUrl, { id: section.dataset.id });
                section.remove();
            } catch (error) {
                showError(error.message);
                button.disabled = false;
            }
        } else if (button.classList.contains('js-delete-tag')) {
            const item = button.closest('.tag-item');
            const section = item.closest('.tag-kind');
            const name = item.querySelector('.js-display').textContent;
            if (!confirm(`Eliminare il tag «${name}»?`)) return;
            button.disabled = true;
            try {
                await post(urls.deleteTagUrl, { id: item.dataset.id });
                item.remove();
                refreshSection(section);
            } catch (error) {
                showError(error.message);
                button.disabled = false;
            }
        }
    });

    kindsBox.addEventListener('keydown', event => {
        if (!event.target.classList.contains('js-input')) return;
        const box = event.target.closest('.js-inline-edit');
        if (event.key === 'Enter') {
            event.preventDefault();
            confirmEdit(box);
        } else if (event.key === 'Escape') {
            event.preventDefault();
            endEdit(box);
        }
    });

    kindsBox.addEventListener('change', async event => {
        const input = event.target;
        if (!input.classList.contains('js-free-add')) return;
        const section = input.closest('.tag-kind');
        input.disabled = true;
        try {
            await post(urls.setFreeAddUrl, { id: section.dataset.id, freeAdd: input.checked });
        } catch (error) {
            input.checked = !input.checked;
            showError(error.message);
        } finally {
            input.disabled = false;
        }
    });

    kindsBox.addEventListener('submit', async event => {
        const form = event.target;
        if (!form.classList.contains('js-add-tag')) return;
        event.preventDefault();
        const section = form.closest('.tag-kind');
        const input = form.querySelector('input');
        const button = form.querySelector('button');
        button.disabled = true;
        try {
            const item = fromHtml(await post(urls.addTagUrl, { kindId: section.dataset.id, name: input.value }));
            insertTag(section, item);
            refreshSection(section);
            input.value = '';
            input.focus();
        } catch (error) {
            showError(error.message);
        } finally {
            button.disabled = false;
        }
    });

    addKindForm.addEventListener('submit', async event => {
        event.preventDefault();
        const input = addKindForm.querySelector('input');
        const button = addKindForm.querySelector('button');
        button.disabled = true;
        try {
            kindsBox.append(fromHtml(await post(urls.addKindUrl, { description: input.value })));
            input.value = '';
        } catch (error) {
            showError(error.message);
        } finally {
            button.disabled = false;
        }
    });

    // ---------------------------------------------------------------- trascinamento

    // Elemento trascinato: { type: 'kind' | 'tag', element, ... }.
    let dragging = null;

    // Le caselle di testo dentro un elemento trascinabile non permetterebbero di selezionare il testo col mouse:
    // finché il puntatore è premuto su un controllo, gli elementi che lo contengono non si trascinano.
    let undraggable = [];
    document.addEventListener('pointerdown', event => {
        if (!event.target.closest('input, textarea, select, label')) return;
        for (let node = event.target.closest('[draggable="true"]'); node; node = node.parentElement?.closest('[draggable="true"]')) {
            node.draggable = false;
            undraggable.push(node);
        }
    });
    document.addEventListener('pointerup', () => {
        for (const node of undraggable)
            if (!node.querySelector('.js-inline-edit.editing')) node.draggable = true;
        undraggable = [];
    });

    function clearDropTargets() {
        kindsBox.querySelectorAll('.drop-target').forEach(s => s.classList.remove('drop-target'));
    }

    kindsBox.addEventListener('dragstart', event => {
        const tag = event.target.closest('.tag-item');
        const section = event.target.closest('.tag-kind');
        if (tag) {
            dragging = { type: 'tag', element: tag, from: section };
        } else if (section) {
            dragging = { type: 'kind', element: section, order: sections().map(s => s.dataset.id).join() };
        } else {
            return;
        }
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', dragging.element.dataset.id);
        // La classe va aggiunta dopo che il browser ha catturato l'immagine dell'elemento trascinato.
        requestAnimationFrame(() => dragging?.element.classList.add('dragging'));
    });

    kindsBox.addEventListener('dragover', event => {
        if (!dragging) return;
        const section = event.target.closest('.tag-kind');
        if (!section) return;

        if (dragging.type === 'tag') {
            clearDropTargets();
            if (section === dragging.from) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = 'move';
            section.classList.add('drop-target');
        } else {
            event.preventDefault();
            event.dataTransfer.dropEffect = 'move';
            if (section === dragging.element) return;
            // Sposta subito la sezione trascinata prima o dopo quella sotto il puntatore.
            const rect = section.getBoundingClientRect();
            const before = event.clientY < rect.top + rect.height / 2;
            kindsBox.insertBefore(dragging.element, before ? section : section.nextElementSibling);
        }
    });

    kindsBox.addEventListener('dragleave', event => {
        const section = event.target.closest('.tag-kind');
        if (section && !section.contains(event.relatedTarget)) section.classList.remove('drop-target');
    });

    kindsBox.addEventListener('drop', async event => {
        if (!dragging) return;
        event.preventDefault();
        if (dragging.type !== 'tag') return;

        const target = event.target.closest('.tag-kind');
        const { element: item, from } = dragging;
        clearDropTargets();
        if (!target || target === from) return;

        item.classList.add('opacity-50');
        try {
            await post(urls.moveTagUrl, { id: item.dataset.id, kindId: target.dataset.id });
            insertTag(target, item);
            refreshSection(from);
            refreshSection(target);
        } catch (error) {
            showError(error.message);
        } finally {
            item.classList.remove('opacity-50');
        }
    });

    kindsBox.addEventListener('dragend', async () => {
        if (!dragging) return;
        const current = dragging;
        dragging = null;
        current.element.classList.remove('dragging');
        clearDropTargets();

        if (current.type !== 'kind') return;
        const ids = sections().map(s => s.dataset.id);
        if (ids.join() === current.order) return;
        try {
            await post(urls.reorderKindsUrl, ids.map(id => ['ids', id]));
        } catch (error) {
            showError(error.message + ' L\'ordine mostrato potrebbe non essere quello salvato: ricarica la pagina.');
        }
    });
})();
