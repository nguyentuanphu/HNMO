window.hnmoAuth = {
    submitPost: function (action, fields) {
        const form = document.createElement('form');
        form.method = 'POST';
        form.action = action;
        if (fields) {
            for (const [key, value] of Object.entries(fields)) {
                if (value !== undefined && value !== null) {
                    const input = document.createElement('input');
                    input.type = 'hidden';
                    input.name = key;
                    input.value = String(value);
                    form.appendChild(input);
                }
            }
        }
        document.body.appendChild(form);
        form.submit();
    }
};
