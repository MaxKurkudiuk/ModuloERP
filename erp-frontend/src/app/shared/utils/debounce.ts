// Batches rapid-fire calls into a single one after a quiet window (e.g. text
// search keystrokes). schedule() restarts the window on every call; cancel()
// drops a pending call — used when an instant control (a select, a date
// picker, the reset button) takes over before the window elapses, so no
// stale request lands after it. Components that stop using the debouncer
// should cancel() it on destroy.
export function createDebouncer(
  callback: () => void,
  waitMs = 300,
): { schedule: () => void; cancel: () => void } {
  let timer: ReturnType<typeof setTimeout> | null = null;

  const schedule = (): void => {
    if (timer !== null) {
      clearTimeout(timer);
    }
    timer = setTimeout(() => {
      timer = null;
      callback();
    }, waitMs);
  };

  const cancel = (): void => {
    if (timer !== null) {
      clearTimeout(timer);
      timer = null;
    }
  };

  return { schedule, cancel };
}
