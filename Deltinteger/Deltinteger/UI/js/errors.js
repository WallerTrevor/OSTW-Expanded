// Loaded before the editor's modules as a plain script, so even an error that stops a module from loading
// (a syntax error, a missing file) is shown on the page instead of leaving it blank.
window.addEventListener('error', function (event) {
  var box = document.getElementById('fatal');
  if (!box) return;
  box.hidden = false;
  // Firefox leaves the message out of `stack`; Chrome starts it with the message.
  var error = event.error;
  var stack = error && error.stack || '';
  var described = !error ? event.message : stack.indexOf(String(error)) === 0 ? stack : String(error) + (stack ? '\n' + stack : '');
  box.textContent = 'Something went wrong in the editor:\n' + described +
    (event.filename ? '\n' + event.filename + ':' + event.lineno : '');
});

// Testing only: ?shot=4000 holds a headless browser's screenshot back by that long, because the page's load
// event waits for this image, so the screenshot shows the page after it has fetched its data.
// Read now: the editor clears the address once it has taken its key from it.
var screenshotDelay = /[?&]shot=(\d+)/.exec(location.search);
document.addEventListener('DOMContentLoaded', function () {
  if (!screenshotDelay) return;
  var image = document.createElement('img');
  image.hidden = true;
  image.alt = '';
  image.src = '/dev/delay?ms=' + screenshotDelay[1];
  document.body.appendChild(image);
});
