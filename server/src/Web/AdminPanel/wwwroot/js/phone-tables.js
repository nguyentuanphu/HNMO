"use strict";
// On a phone a table becomes a list of boxes, one per row, where each value carries the name of its column. The names
// come from the table's own header, so every admin page gets this without a change of its own. The layout itself is in
// forms.css and works on phones only.
(() => {
    const label = (cell) => ((cell.querySelector('.col-title') ?? cell).textContent ?? '').replace(/\s+/g, ' ').trim();
    const isVi = () => (document.documentElement.lang || '').toLowerCase().startsWith('vi');

    const findLabelRow = (head) => {
        if (!head?.rows?.length) {
            return null;
        }
        let fallback = null;
        for (const row of head.rows) {
            const hasFilter = !!row.querySelector('input, select');
            row.classList.toggle('stack-table__filter', hasFilter);
            if (!hasFilter && !fallback) {
                fallback = row;
            }
        }
        return fallback ?? head.rows[0];
    };

    const syncSortPicker = (table, head) => {
        const sortButtons = head
            ? [...head.querySelectorAll('th, td')]
                .map((cell) => ({ cell, btn: cell.querySelector('button.col-title, button, a') }))
                .filter((x) => x.btn && label(x.cell))
            : [];
        const host = table.closest('.table-responsive') ?? table.parentElement;
        if (!host) {
            return;
        }
        let select = host.querySelector(':scope > select.stack-table-sort');
        if (sortButtons.length === 0) {
            if (select) {
                select.remove();
            }
            return;
        }
        if (!select) {
            select = document.createElement('select');
            select.className = 'form-select stack-table-sort';
            select.setAttribute('aria-label', isVi() ? 'Sắp xếp' : 'Sort by');
            host.insertBefore(select, table);
        }
        const optionsKey = sortButtons.map((x) => label(x.cell)).join('|');
        if (select.dataset.optionsKey !== optionsKey) {
            select.dataset.optionsKey = optionsKey;
            select.innerHTML = '';
            const placeholder = document.createElement('option');
            placeholder.value = '';
            placeholder.textContent = isVi() ? 'Sắp xếp theo...' : 'Sort by...';
            select.appendChild(placeholder);
            sortButtons.forEach((x, idx) => {
                const opt = document.createElement('option');
                opt.value = String(idx);
                opt.textContent = label(x.cell);
                select.appendChild(opt);
            });
            select.onchange = () => {
                const idx = parseInt(select.value, 10);
                if (!Number.isNaN(idx) && sortButtons[idx]) {
                    sortButtons[idx].btn.click();
                }
            };
        }
    };

    const prepare = (table) => {
        const head = findLabelRow(table.tHead);
        if (!head || table.dataset.phone === 'off') {
            return;
        }
        const names = [];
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
        document.querySelectorAll('main table').forEach(prepare);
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
