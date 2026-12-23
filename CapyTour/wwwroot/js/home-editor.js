// Modifica della home con TinyMCE. A differenza dell'editor delle email (email-editor.js) il risultato è mostrato
// da un browser, nello stile del sito: non servono le limitazioni su elementi e stili imposte dai client di posta.
(() => {
    const script = document.currentScript;
    const saveUrl = script.dataset.saveUrl;
    const homeUrl = script.dataset.homeUrl;
    const maxSaveBytes = Number(script.dataset.maxSaveBytes);
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]').value;

    const saveButton = document.getElementById('btn-home-save');
    const errorBox = document.getElementById('home-error');
    const imageInput = document.getElementById('home-image-file');

    const showError = message => {
        errorBox.textContent = message;
        errorBox.classList.toggle('d-none', !message);
    };

    // Inserisce o modifica il link nella selezione; con l'indirizzo vuoto lo rimuove.
    const openLinkDialog = editor => {
        const anchor = editor.dom.getParent(editor.selection.getNode(), 'a[href]');
        editor.windowManager.open({
            title: 'Link',
            body: {
                type: 'panel',
                items: [{ type: 'input', name: 'href', label: 'Indirizzo', placeholder: 'https://…' }]
            },
            initialData: { href: anchor ? editor.dom.getAttrib(anchor, 'href') : '' },
            buttons: [
                { type: 'cancel', text: 'Annulla' },
                { type: 'submit', text: 'OK', buttonType: 'primary' }
            ],
            onSubmit: dialog => {
                const href = dialog.getData().href.trim();
                dialog.close();
                if (!href) {
                    editor.execCommand('unlink');
                } else if (!anchor && editor.selection.isCollapsed()) {
                    editor.insertContent(editor.dom.createHTML('a', { href }, editor.dom.encode(href)));
                } else {
                    editor.execCommand('mceInsertLink', false, { href });
                }
            }
        });
    };

    // L'immagine scelta resta nell'editor, incorporata nel testo: diventa un file sul server solo al salvataggio.
    const openImageDialog = (editor, src) => {
        editor.windowManager.open({
            title: 'Immagine',
            body: {
                type: 'panel',
                items: [{ type: 'input', name: 'alt', label: 'Descrizione, per chi non può vedere l\'immagine' }]
            },
            buttons: [
                { type: 'cancel', text: 'Annulla' },
                { type: 'submit', text: 'Inserisci', buttonType: 'primary' }
            ],
            onSubmit: dialog => {
                const alt = dialog.getData().alt.trim();
                dialog.close();
                editor.insertContent(editor.dom.createHTML('img', { src, alt }));
            }
        });
    };

    imageInput.addEventListener('change', () => {
        const file = imageInput.files[0];
        imageInput.value = '';
        if (!file) {
            return;
        }
        const reader = new FileReader();
        reader.addEventListener('load', () => openImageDialog(tinymce.get('home-content'), reader.result));
        reader.addEventListener('error', () => showError('Impossibile leggere l\'immagine.'));
        reader.readAsDataURL(file);
    });

    tinymce.init({
        selector: '#home-content',
        inline: true,
        // Toolbar sempre visibile sopra il testo, invece che flottante solo con il focus.
        fixed_toolbar_container: '#home-content-toolbar',
        toolbar_persist: true,
        license_key: 'gpl',
        menubar: false,
        plugins: 'table lists',
        toolbar: 'undo redo | blocks | bold italic underline | forecolor backcolor | alignleft aligncenter alignright | bullist numlist | homelink homeimage table | calendar | removeformat',
        // Gli indirizzi relativi dipenderebbero dalla pagina dell'editor, diversa da quella della home.
        relative_urls: false,
        // Le immagini, anche incollate o trascinate, si inviano insieme al testo al salvataggio.
        automatic_uploads: false,
        images_file_types: 'png,jpg,jpeg,gif,webp',
        table_default_attributes: { class: 'table table-bordered' },
        table_default_styles: {},
        setup: editor => {
            editor.ui.registry.addButton('homelink', {
                icon: 'link',
                tooltip: 'Link',
                onAction: () => openLinkDialog(editor)
            });
            editor.ui.registry.addButton('homeimage', {
                icon: 'image',
                tooltip: 'Immagine',
                onAction: () => imageInput.click()
            });
            editor.ui.registry.addButton('calendar', {
                text: 'Calendario',
                tooltip: 'Inserisci il calendario degli eventi',
                onAction: () => editor.insertContent('<p>{{calendar}}</p>')
            });
            // In modalità inline la toolbar si crea solo al primo focus: la mostriamo subito.
            editor.on('init', () => {
                editor.ui.show();
                saveButton.disabled = false;
            });
        }
    });

    saveButton.disabled = true;
    saveButton.addEventListener('click', () => {
        const data = jQuery.param({
            html: tinymce.get('home-content').getContent(),
            __RequestVerificationToken: antiforgeryToken
        });
        if (data.length > maxSaveBytes) {
            showError('Le immagini aggiunte sono troppo grandi: in un salvataggio possono occupare in tutto circa 20 MB.');
            return;
        }
        saveButton.disabled = true;
        showError('');
        jQuery.ajax({
            url: saveUrl,
            type: 'post',
            data,
            success: () => window.location.assign(homeUrl),
            error: xhr => {
                saveButton.disabled = false;
                showError(xhr.status === 400 && xhr.responseText ? xhr.responseText : 'Errore nel salvataggio.');
            }
        });
    });
})();
