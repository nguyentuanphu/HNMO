// On a phone a table becomes a list of boxes, one per row, where each value carries the name of its column. The names
// come from the table's own header, so every admin page gets this without a change of its own. The layout itself is in
// forms.css and works on phones only.
(() => {
    const label = (cell: Element): string => ((cell.querySelector('.col-title') ?? cell).textContent ?? '').replace(/\s+/g, ' ').trim();

    const prepare = (table: HTMLTableElement): void => {
        const head = table.tHead?.rows[table.tHead.rows.length - 1];
        if (!head || table.dataset.phone === 'off') {
            return;
        }

        const names: string[] = [];
        for (const cell of head.cells) {
            const text = cell.querySelector('input,select') ? '' : label(cell);
            for (let i = 0; i < cell.colSpan; i++) {
                names.push(text);
            }
        }

        table.classList.add('stack-table');
        table.classList.toggle('stack-table--sorts', !!head.querySelector('button,a,input,select'));
        for (const body of table.tBodies) {
            for (const row of body.rows) {
                let column = 0;
                for (const cell of row.cells) {
                    const name = cell.colSpan > 1 ? '' : names[column] ?? '';
                    if ((!cell.dataset.label || cell.dataset.autoLabel) && (cell.dataset.label ?? '') !== name) {
                        cell.dataset.label = name;
                        cell.dataset.autoLabel = '1';
                    }

                    column += cell.colSpan;
                }
            }
        }
    };

    let waiting = false;
    const prepareAll = () => {
        waiting = false;
        document.querySelectorAll<HTMLTableElement>('main table').forEach(prepare);
    };
    const later = () => {
        if (!waiting) {
            waiting = true;
            requestAnimationFrame(prepareAll);
        }
    };

    new MutationObserver(later).observe(document.body, { childList: true, subtree: true, characterData: true });
    later();
})();
