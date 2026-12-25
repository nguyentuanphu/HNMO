// On a phone a table becomes a list of boxes, one per row, where each value carries the name of its column. The names
// come from the table's own header, so every admin page gets this without a change of its own. The layout itself is in
// forms.css and works on phones only.
(() => {
    const label = (cell: Element): string => ((cell.querySelector('.col-title') ?? cell).textContent ?? '').replace(/\s+/g, ' ').trim();
    const isVi = (): boolean => (document.documentElement.lang || '').toLowerCase().startsWith('vi');

    const findLabelRow = (head: HTMLTableSectionElement | null): HTMLTableRowElement | null => {
        if (!head?.rows?.length) {
            return null;
        }
        let fallback: HTMLTableRowElement | null = null;
        for (const row of head.rows) {
            const hasFilter = !!row.querySelector('input, select');
            row.classList.toggle('stack-table__filter', hasFilter);
            if (!hasFilter && !fallback) {
                fallback = row;
            }
        }
        return fallback ?? head.rows[0] ?? null;
    };

    const sortButtonsOf = (head: HTMLTableRowElement | null) => [...(head?.querySelectorAll('th, td') ?? [])]
        .map((cell) => ({ name: label(cell), button: cell.querySelector<HTMLElement>('button.col-title, button, a') }))
        .filter((column) => column.button && column.name);

    const syncSortPicker = (table: HTMLTableElement, head: HTMLTableRowElement): void => {
        const names = sortButtonsOf(head).map((column) => column.name);
        const host = table.closest('.table-responsive') ?? table.parentElement;
        if (!host) {
            return;
        }

        let select = host.querySelector<HTMLSelectElement>(':scope > select.stack-table-sort');
        if (names.length === 0) {
            select?.remove();
            return;
        }

        if (!select) {
            select = document.createElement('select');
            select.className = 'form-select stack-table-sort';
            select.setAttribute('aria-label', isVi() ? 'Sắp xếp' : 'Sort by');
            host.insertBefore(select, host === table.parentElement ? table : host.firstChild);
        }

        const picker = select;
        // Looked up at the moment of the choice: the page may have drawn its table anew since.
        picker.onchange = () => {
            sortButtonsOf(findLabelRow(table.tHead))[parseInt(picker.value, 10)]?.button?.click();
        };
        const optionsKey = names.join('|');
        if (picker.dataset.optionsKey !== optionsKey) {
            picker.dataset.optionsKey = optionsKey;
            const placeholder = new Option(isVi() ? 'Sắp xếp theo...' : 'Sort by...', '');
            picker.replaceChildren(placeholder, ...names.map((name, index) => new Option(name, String(index))));
        }
    };

    const prepare = (table: HTMLTableElement): void => {
        const head = findLabelRow(table.tHead);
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
        syncSortPicker(table, head);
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
