// The week calendar of the timetable: some browsers only drag what carries data, and the arrow keys move a time, not the page.
(() => {
    const onTime = (event: Event): boolean => event.target instanceof Element && event.target.closest('.week-chip') !== null;
    document.addEventListener('dragstart', (event) => {
        if (event.dataTransfer && onTime(event)) {
            event.dataTransfer.setData('text/plain', '');
            event.dataTransfer.effectAllowed = 'move';
        }
    });
    document.addEventListener('keydown', (event) => {
        if ((event.key === 'ArrowUp' || event.key === 'ArrowDown') && onTime(event)) {
            event.preventDefault();
        }
    });
})();
