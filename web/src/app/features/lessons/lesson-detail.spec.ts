import { HttpErrorResponse, HttpEvent, HttpEventType, HttpResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { LessonsApi } from '../../core/api.services';
import { I18n } from '../../core/i18n';
import { LessonResource } from '../../core/models';
import { LessonDetailPage } from './lesson-detail';

describe('Lesson file upload', () => {
  let events: Subject<HttpEvent<LessonResource>>;
  let api: { get: ReturnType<typeof vi.fn>; upload: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    events = new Subject();
    api = { get: vi.fn(() => of({ resources: [] })), upload: vi.fn(() => events) };
    TestBed.configureTestingModule({
      imports: [LessonDetailPage],
      providers: [
        { provide: LessonsApi, useValue: api },
        { provide: I18n, useValue: { t: (key: string) => key } },
      ],
    }).overrideComponent(LessonDetailPage, { set: { template: '', imports: [] } });
  });

  function setup() {
    const fixture = TestBed.createComponent(LessonDetailPage);
    fixture.componentRef.setInput('id', 'lesson-1');
    fixture.detectChanges();
    return { fixture, page: fixture.componentInstance };
  }

  function select(page: LessonDetailPage, size = 100, name = 'lesson.mp4') {
    const file = new File(['video'], name);
    Object.defineProperty(file, 'size', { value: size });
    const input = { files: [file], value: name };
    page.upload({ target: input } as unknown as Event);
    expect(input.value).toBe(''); // Selecting the same file again must allow retry.
    return file;
  }

  it('reports real progress and waits for the response before showing success', () => {
    const { page } = setup();
    select(page);
    const initialLoads = api.get.mock.calls.length;
    events.next({ type: HttpEventType.UploadProgress, loaded: 25, total: 100 });
    expect(page['uploadPercent']()).toBe(25);
    events.next({ type: HttpEventType.UploadProgress, loaded: 100, total: 100 });
    expect(page['uploadPercent']()).toBe(100);
    expect(page['uploading']()).toBe(true);
    expect(page['uploadMessage']()).toBe('lessons.uploadProcessing');
    expect(api.get).toHaveBeenCalledTimes(initialLoads);
    events.next(new HttpResponse({ body: {} as LessonResource }));
    events.complete();
    expect(page['uploading']()).toBe(false);
    expect(page['uploadMessage']()).toBe('lessons.uploadComplete');
    expect(api.get).toHaveBeenCalledTimes(initialLoads + 1);
  });

  it('uses the selected file size when the browser omits a progress total', () => {
    const { page } = setup();
    select(page);
    events.next({ type: HttpEventType.UploadProgress, loaded: 50 });
    expect(page['uploadPercent']()).toBe(50);
    events.next({ type: HttpEventType.Sent });
    expect(page['uploadPercent']()).toBe(0);
  });

  it.each([0, 3 * 1024 ** 3 + 1])('rejects invalid size %s before starting a request', (size) => {
    const { page } = setup();
    select(page, size);
    expect(api.upload).not.toHaveBeenCalled();
    expect(page['uploadError']()).toBe('lessons.uploadInvalidSize');
    expect(page['uploading']()).toBe(false);
  });

  it('rejects unsupported file types before starting a request', () => {
    const { page } = setup();
    select(page, 100, 'program.exe');
    expect(api.upload).not.toHaveBeenCalled();
    expect(page['uploadError']()).toBe('lessons.uploadInvalidType');
  });

  it('allows the 3 GB boundary without allocating a 3 GB test file', () => {
    const { page } = setup();
    const file = select(page, 3 * 1024 ** 3);
    expect(api.upload).toHaveBeenCalledWith('lesson-1', file);
  });

  it('stops observing an upload on cancellation and allows retry', () => {
    const { page } = setup();
    select(page);
    page.cancelUpload();
    expect(events.observed).toBe(false);
    expect(page['uploading']()).toBe(false);
    expect(page['uploadMessage']()).toBe('lessons.uploadCancelled');
    select(page);
    expect(api.upload).toHaveBeenCalledTimes(2);
    expect(page['uploading']()).toBe(true);
  });

  it('aborts the active upload when the page is destroyed', () => {
    const { page, fixture } = setup();
    select(page);
    fixture.destroy();
    expect(events.observed).toBe(false);
  });

  it('clears the busy state and shows hosting errors even for an immediate failure', () => {
    const { page } = setup();
    api.upload.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 413, error: '<html>Too large</html>' })));
    select(page);
    expect(page['uploading']()).toBe(false);
    expect(page['uploadError']()).toBe('lessons.uploadSizeError (HTTP 413)');
  });
});
