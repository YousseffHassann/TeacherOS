import { HttpErrorResponse } from '@angular/common/http';

/** Hosts can return HTML instead of ProblemDetails; never display that HTML as an error. */
export function lessonUploadError(response: HttpErrorResponse, t: (key: string) => string): string {
  const key = (() => {
    switch (response.status) {
      case 0: return 'lessons.uploadNetworkError';
      case 401: return 'lessons.uploadSessionError';
      case 402: return 'lessons.uploadSubscriptionError';
      case 403: return 'lessons.uploadPermissionError';
      case 404: return 'lessons.uploadNotFoundError';
      case 408:
      case 504: return 'lessons.uploadTimeoutError';
      case 411: return 'lessons.uploadLengthError';
      case 413: return 'lessons.uploadSizeError';
      case 415: return 'lessons.uploadFormatError';
      case 429: return 'lessons.uploadBusyError';
      case 507: return 'lessons.uploadStorageError';
      default: return response.status >= 500 ? 'lessons.uploadServerError' : 'lessons.uploadRetryError';
    }
  })();
  const problem = response.error;
  const detail = problem && typeof problem === 'object' && typeof problem.detail === 'string'
    ? problem.detail.trim() : '';
  // Preserve application validation details (e.g. extension or an unavailable lesson).
  const message = detail ? `${detail} ${t(key)}` : t(key);
  return response.status ? `${message} (HTTP ${response.status})` : message;
}
