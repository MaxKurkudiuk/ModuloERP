/** Narrows an unknown rejection to an HTTP status code (e.g. HttpErrorResponse). */
export function isHttpError(err: unknown, status: number): boolean {
  return (
    typeof err === 'object' &&
    err !== null &&
    'status' in err &&
    (err as { status: unknown }).status === status
  );
}

// Prefers the backend message: a plain-text body, then the first
// ValidationProblemDetails entry, then `detail`, then `title`. Falls back to
// the caller's Ukrainian message when the rejection carries nothing readable.
export function readErrorMessage(err: unknown, fallback: string): string {
  const error = (err as { error?: unknown } | null)?.error;
  if (typeof error === 'string' && error) {
    return error;
  }
  if (typeof error === 'object' && error !== null) {
    const problem = error as { title?: unknown; detail?: unknown; errors?: unknown };
    if (problem.errors && typeof problem.errors === 'object') {
      const first = Object.values(problem.errors as Record<string, unknown>).flat()[0];
      if (typeof first === 'string' && first) {
        return first;
      }
    }
    if (typeof problem.detail === 'string' && problem.detail) {
      return problem.detail;
    }
    if (typeof problem.title === 'string' && problem.title) {
      return problem.title;
    }
  }
  return fallback;
}
