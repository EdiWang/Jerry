const statusElement = document.getElementById("script-status");

if (statusElement) {
  statusElement.textContent = "JavaScript loaded successfully.";
  statusElement.dataset.loaded = "true";
}
