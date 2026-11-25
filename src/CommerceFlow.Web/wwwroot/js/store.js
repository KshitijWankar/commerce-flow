document.querySelectorAll('form').forEach(form => {
    form.addEventListener('submit', event => {
        if (!form.checkValidity()) return;
        if (form.dataset.submitting === 'true') { event.preventDefault(); return; }
        form.dataset.submitting = 'true';
        form.setAttribute('aria-busy', 'true');
        const button = event.submitter || form.querySelector('button[type="submit"]');
        if (button) {
            button.dataset.originalText = button.textContent;
            button.disabled = true;
            button.textContent = form.method.toLowerCase() === 'get' ? 'Loading…' : 'Submitting…';
        }
    });
});
window.addEventListener('pageshow', () => {
    document.querySelectorAll('form[data-submitting]').forEach(form => {
        delete form.dataset.submitting;
        form.removeAttribute('aria-busy');
        form.querySelectorAll('button[data-original-text]').forEach(button => {
            button.textContent = button.dataset.originalText;
            button.disabled = false;
            delete button.dataset.originalText;
        });
    });
});

