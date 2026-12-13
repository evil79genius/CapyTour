// Modelli email: elenco con modifica in un modal, testo HTML scritto con TinyMCE (stessa configurazione
// dell'editor del modello PEC di LiberiSubito2026). Il salvataggio sovrascrive il modello.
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

    const editorOptions = {
        selector: '#email-body',
        inline: true,
        license_key: 'gpl',
        menubar: false,
        plugins: 'table lists',
        toolbar: 'undo redo | bold italic underline | forecolor backcolor | alignleft aligncenter | bullist numlist | table | removeformat',
        valid_elements: 'p[style],br,b,i,u,strong,em,span[style],ul[style],ol[style],li[style],table[style|border|class],tbody,thead,tfoot,tr,#td[colspan|rowspan|style|class],#th[colspan|rowspan|style|class]',
        valid_styles: {
            '*': 'text-align',
            'span': 'text-decoration,color,background-color',
            'table': 'width,border-collapse,table-layout',
            'td': 'width,height,vertical-align,text-align',
            'th': 'width,height,vertical-align,text-align',
            'p': 'text-align'
        },
        forced_root_block: 'p',
        convert_newlines_to_brs: false,
        table_default_attributes: {
            border: '1'
        },
        table_default_header_rows: 1,
        table_default_styles: {
            width: '100%',
            'border-collapse': 'collapse'
        },
        content_style: `
            body { font-family: sans-serif; }
            table { width: 100%; border-collapse: collapse; table-layout: auto; }
            td, th { border: 1px solid #999; padding: 8px 10px; min-width: 60px; vertical-align: top; }
        `,
        setup: function (editor) {
            // Le celle dell'intestazione diventano <th> grigie in grassetto.
            const normalizeTables = () => {
                editor.getBody().querySelectorAll('thead tr').forEach(tr => {
                    [...tr.children].forEach(cell => {
                        if (cell.tagName === 'TD') {
                            const th = document.createElement('th');
                            for (const attr of cell.attributes) {
                                th.setAttribute(attr.name, attr.value);
                            }
                            th.setAttribute('scope', 'col');
                            th.style.backgroundColor = '#d9d9d9';
                            th.style.fontWeight = 'bold';
                            th.innerHTML = cell.innerHTML;
                            cell.replaceWith(th);
                        } else if (cell.tagName === 'TH') {
                            cell.setAttribute('scope', 'col');
                            cell.style.backgroundColor = '#d9d9d9';
                            cell.style.fontWeight = 'bold';
                        }
                    });
                });
            };
            editor.on('init', normalizeTables);
            editor.on('SetContent', normalizeTables);
            editor.on('Change', normalizeTables);
            editor.on('ExecCommand', normalizeTables);
        }
    };

    // Il modal di Bootstrap trattiene il focus: senza questo i popup di TinyMCE non ricevono l'input.
    document.addEventListener('focusin', e => {
        if (e.target.closest('.tox-tinymce, .tox-tinymce-aux, .moxman-window, .tam-assetmanager-root') !== null) {
            e.stopImmediatePropagation();
        }
    });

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
