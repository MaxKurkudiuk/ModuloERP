import { createDebouncer } from './debounce';

describe('createDebouncer', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('fires the callback once after the wait window', () => {
    const callback = vi.fn();
    const debouncer = createDebouncer(callback, 300);

    debouncer.schedule();
    vi.advanceTimersByTime(299);
    expect(callback).not.toHaveBeenCalled();

    vi.advanceTimersByTime(1);
    expect(callback).toHaveBeenCalledTimes(1);
  });

  it('restarts the window on every schedule', () => {
    const callback = vi.fn();
    const debouncer = createDebouncer(callback, 300);

    debouncer.schedule();
    vi.advanceTimersByTime(200);
    debouncer.schedule();
    vi.advanceTimersByTime(200);
    expect(callback).not.toHaveBeenCalled();

    vi.advanceTimersByTime(100);
    expect(callback).toHaveBeenCalledTimes(1);
  });

  it('cancel drops a pending call', () => {
    const callback = vi.fn();
    const debouncer = createDebouncer(callback, 300);

    debouncer.schedule();
    debouncer.cancel();
    vi.advanceTimersByTime(300);
    expect(callback).not.toHaveBeenCalled();
  });

  it('schedule after cancel starts a fresh window', () => {
    const callback = vi.fn();
    const debouncer = createDebouncer(callback, 300);

    debouncer.schedule();
    debouncer.cancel();
    debouncer.schedule();
    vi.advanceTimersByTime(300);
    expect(callback).toHaveBeenCalledTimes(1);
  });
});
