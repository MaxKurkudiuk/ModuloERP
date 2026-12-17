import { saveBlob } from './download';

// Patches URL.createObjectURL/revokeObjectURL and HTMLAnchorElement.click so
// the download can be asserted without touching the real browser APIs.
function mockDownloads(): {
  clicked: { href: string; download: string; attached: boolean }[];
  revoked: string[];
  restore: () => void;
} {
  const clicked: { href: string; download: string; attached: boolean }[] = [];
  const revoked: string[] = [];
  const originalCreate = URL.createObjectURL;
  const originalRevoke = URL.revokeObjectURL;
  const originalClick = HTMLAnchorElement.prototype.click;
  URL.createObjectURL = () => 'blob:mock';
  URL.revokeObjectURL = (url: string) => revoked.push(url);
  HTMLAnchorElement.prototype.click = function (this: HTMLAnchorElement) {
    clicked.push({
      href: this.href,
      download: this.download,
      attached: document.body.contains(this),
    });
  };
  return {
    clicked,
    revoked,
    restore: () => {
      URL.createObjectURL = originalCreate;
      URL.revokeObjectURL = originalRevoke;
      HTMLAnchorElement.prototype.click = originalClick;
    },
  };
}

// Lets the deferred revoke timer fire before restoring the URL mocks.
function flushRevokeTimer(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

describe('saveBlob', () => {
  it('wraps the blob in an object URL and downloads it under the given name', async () => {
    const downloads = mockDownloads();
    try {
      saveBlob(new Blob(['%PDF-1.4'], { type: 'application/pdf' }), 'invoice-7.pdf');

      expect(downloads.clicked).toEqual([
        { href: 'blob:mock', download: 'invoice-7.pdf', attached: true },
      ]);
      // The temporary anchor is removed straight after the click.
      expect(document.body.querySelectorAll('a[download]')).toHaveLength(0);
    } finally {
      await flushRevokeTimer();
      downloads.restore();
    }
  });

  it('revokes the object URL on a later task, after the click', async () => {
    const downloads = mockDownloads();
    try {
      saveBlob(new Blob(['a,b'], { type: 'text/csv' }), 'stock-movements.csv');

      expect(downloads.clicked).toHaveLength(1);
      expect(downloads.revoked).toEqual([]);
      await flushRevokeTimer();
      expect(downloads.revoked).toEqual(['blob:mock']);
    } finally {
      await flushRevokeTimer();
      downloads.restore();
    }
  });
});
