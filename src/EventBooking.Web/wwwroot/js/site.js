// htmx leaves the page alone on an error reply, so say why the wall didn't change.
document.addEventListener('htmx:responseError', event => {
  if (event.detail.xhr.status === 429) {
    document.getElementById('result-count').textContent = 'Slow down a little. Try again in a minute.';
  }
});
