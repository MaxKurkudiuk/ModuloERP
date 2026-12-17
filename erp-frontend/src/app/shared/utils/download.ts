// Triggers a browser-side download of a Blob received from the API:
// wraps it in an object URL and clicks a temporary <a download>. The anchor is
// attached to the DOM (Safari ignores detached clicks) and the URL is revoked
// on the next task so the browser can start the download first.
export function saveBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
