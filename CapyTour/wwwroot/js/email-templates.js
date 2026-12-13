// Modelli email: elenco con modifica in un modal, testo HTML scritto con TinyMCE (configurazione in
// email-editor.js). Il salvataggio sovrascrive il modello.
(() => {
    const script = document.currentScript;
    const editorUrl = script.dataset.editorUrl;
    const saveUrl = script.dataset.saveUrl;
    const deleteUrl = script.dataset.deleteUrl;
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]').value;

    const modalElement = document.getElementById('templateEditor');
    const modalBody = document.getElementById('template-editor-body');
    const saveButton = document.getElementById('btn-template-save');
    const templateEditor = new bootstrap.Modal(modalElement);

    const editorOptions = CapyEmailEditor.options('#email-body', '#email-body-toolbar');

    const showError = message => {
        const error = document.getElementById('email-template-error');
        if (!error) {
            alert(message);
            return;
        }
        error.textContent = message;
        error.classList.toggle('d-none', !message);
    };

    const loading = '<div class="text-center py-5"><div class="spinner-border text-primary" role="status"><span class="visually-hidden">Caricamento…</span></div></div>';

    document.querySelectorAll('.js-edit-template').forEach(button => button.addEventListener('click', () => {
        const id = button.dataset.id;
        modalBody.innerHTML = loading;
        saveButton.disabled = true;
        templateEditor.show();
        jQuery.ajax({
            url: editorUrl,
            type: 'get',
            data: id ? { id } : {},
            success: response => {
                tinymce.remove('#email-body');
                jQuery(modalBody).html(response);
                tinymce.init(editorOptions);
                saveButton.disabled = false;
                document.getElementById('email-description').focus();
            },
            error: () => {
                modalBody.innerHTML = '<div class="alert alert-danger" role="alert">Impossibile caricare il modello.</div>';
            }
        });
    }));

    modalElement.addEventListener('hide.bs.modal', () => {
        tinymce.remove('#email-body');
    });

    saveButton.addEventListener('click', () => {
        const container = document.getElementById('email-template');
        if (!container) {
            return;
        }
        const editor = tinymce.get('email-body');
        saveButton.disabled = true;
        showError('');
        jQuery.ajax({
            url: saveUrl,
            type: 'post',
            data: {
                id: container.dataset.id || null,
                description: document.getElementById('email-description').value,
                subject: document.getElementById('email-subject').value,
                body: editor ? editor.getContent() : document.getElementById('email-body').innerHTML,
                __RequestVerificationToken: antiforgeryToken
            },
            success: () => {
                templateEditor.hide();
                window.location.reload();
            },
            error: xhr => {
                saveButton.disabled = false;
                showError(xhr.status === 400 && xhr.responseText ? xhr.responseText : 'Errore nel salvataggio.');
            }
        });
    });

    document.querySelectorAll('.js-delete-template').forEach(button => button.addEventListener('click', () => {
        if (!confirm(`Eliminare il modello «${button.dataset.description}»?`)) {
            return;
        }
        jQuery.ajax({
            url: deleteUrl,
            type: 'post',
            data: { id: button.dataset.id, __RequestVerificationToken: antiforgeryToken },
            success: () => window.location.reload(),
            error: () => alert('Errore nell\'eliminazione.')
        });
    }));
})();
