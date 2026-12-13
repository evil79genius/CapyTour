// Editor HTML delle email (TinyMCE), condiviso dai modelli email e dall'invio diretto ai supporter
// (stessa configurazione dell'editor del modello PEC di LiberiSubito2026).
window.CapyEmailEditor = (() => {
    // Il modal di Bootstrap trattiene il focus: senza questo i popup di TinyMCE non ricevono l'input.
    document.addEventListener('focusin', e => {
        if (e.target.closest('.tox-tinymce, .tox-tinymce-aux, .moxman-window, .tam-assetmanager-root') !== null) {
            e.stopImmediatePropagation();
        }
    });

    /**
     * Opzioni di TinyMCE per l'editor inline nell'elemento `selector`, con la toolbar sempre visibile
     * nell'elemento `toolbarSelector` (posto subito sopra il testo).
     */
    const options = (selector, toolbarSelector) => ({
        selector,
        inline: true,
        // Toolbar sempre visibile sopra il testo, invece che flottante solo con il focus.
        fixed_toolbar_container: toolbarSelector,
        toolbar_persist: true,
        license_key: 'gpl',
        menubar: false,
        plugins: 'table lists',
        toolbar: 'undo redo | bold italic underline | forecolor backcolor | alignleft aligncenter | bullist numlist | table | removeformat',
        // blockquote e a servono per le risposte, che citano il messaggio originale.
        valid_elements: 'p[style],br,b,i,u,strong,em,span[style],ul[style],ol[style],li[style],blockquote[style],a[href|target],table[style|border|class],tbody,thead,tfoot,tr,#td[colspan|rowspan|style|class],#th[colspan|rowspan|style|class]',
        valid_styles: {
            '*': 'text-align',
            'span': 'text-decoration,color,background-color',
            'blockquote': 'margin,padding-left,border-left,color',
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
            // In modalità inline la toolbar si crea solo al primo focus: la mostriamo subito.
            editor.on('init', () => editor.ui.show());
            editor.on('SetContent', normalizeTables);
            editor.on('Change', normalizeTables);
            editor.on('ExecCommand', normalizeTables);
        }
    });

    return { options };
})();
