/** Narrows an unknown rejection to an HTTP status code (e.g. HttpErrorResponse). */
export function isHttpError(err: unknown, status: number): boolean {
  return (
    typeof err === 'object' &&
    err !== null &&
    'status' in err &&
    (err as { status: unknown }).status === status
  );
}
