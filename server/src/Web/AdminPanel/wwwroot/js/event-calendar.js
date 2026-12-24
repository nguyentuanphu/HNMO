// The week calendar of the timetable: some browsers only drag what carries data, and the arrow keys move a time, not the page.
(() => {
    document.addEventListener('dragstart', (event) => {
        if (event.target.closest?.('.week-chip')) {
            event.dataTransfer.setData('text/plain', '');
            event.dataTransfer.effectAllowed = 'move';
        }
    });
    document.addEventListener('keydown', (event) => {
        if ((event.key === 'ArrowUp' || event.key === 'ArrowDown') && event.target.closest?.('.week-chip')) {
            event.preventDefault();
        }
    });
})();
