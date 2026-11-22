import { HttpErrorResponse } from '@angular/common/http';
import { lessonUploadError } from './upload-error';

describe('lesson upload errors', () => {
  const t = (key: string) => key;

  it.each([
    [0, 'Network'], [401, 'Session'], [402, 'Subscription'], [403, 'Permission'],
    [404, 'NotFound'], [408, 'Timeout'], [504, 'Timeout'], [411, 'Length'],
    [413, 'Size'], [415, 'Format'], [429, 'Busy'], [507, 'Storage'], [500, 'Server'], [400, 'Retry'],
  ])('gives actionable guidance for HTTP %s without displaying host HTML', (status, name) => {
    const response = new HttpErrorResponse({ status: Number(status), error: '<html>host error</html>' });
    const suffix = status ? ` (HTTP ${status})` : '';
    expect(lessonUploadError(response, t)).toBe(`lessons.upload${name}Error${suffix}`);
  });

  it('preserves application validation details alongside recovery guidance', () => {
    const response = new HttpErrorResponse({ status: 409, error: { detail: 'File type is not allowed.' } });
    expect(lessonUploadError(response, t)).toBe('File type is not allowed. lessons.uploadRetryError (HTTP 409)');
  });
});
