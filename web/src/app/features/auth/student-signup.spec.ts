import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { StudentSignupPage } from './student-signup';

describe('Student signup parent details', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [StudentSignupPage],
      providers: [
        provideZonelessChangeDetection(), provideRouter([]),
        provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ token: 'join-token' }) } } },
      ],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function render() {
    const fixture = TestBed.createComponent(StudentSignupPage);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne((r) => r.method === 'GET').flush({ centerName: 'Academy', gradeLevel: 'Secondary 2' });
    fixture.detectChanges();
    const set = (id: string, value: string) => {
      const input: HTMLInputElement | HTMLSelectElement = fixture.nativeElement.querySelector(`#${id}`);
      input.value = value;
      input.dispatchEvent(new Event(input.tagName === 'SELECT' ? 'change' : 'input'));
      input.dispatchEvent(new Event('blur'));
      fixture.detectChanges();
    };
    set('firstName', 'Ali'); set('lastName', 'Hassan');
    set('firstNameAr', 'علي'); set('lastNameAr', 'حسن');
    set('phoneNumber', '01012345678');
    set('password', 'StrongPass123'); set('confirmPassword', 'StrongPass123');
    set('parentName', 'Mohamed Hassan'); set('parentPhoneNumber', '01000000001');
    return { fixture, http, set };
  }

  it('sends parent contact details and selected relationship with signup', () => {
    const { fixture, http, set } = render();
    set('parentName', ' Mohamed Hassan ');
    set('parentPhoneNumber', ' 01000000001 ');
    set('parentRelationship', 'Father');
    fixture.componentInstance.submit();
    const request = http.expectOne((r) => r.method === 'POST');
    expect(request.request.body).toMatchObject({
      parentName: 'Mohamed Hassan', parentPhoneNumber: '01000000001',
      parentRelationship: 'Father',
    });
    expect(request.request.body).not.toHaveProperty('parentEmail');
    expect(fixture.nativeElement.querySelector('#parentEmail')).toBeNull();
    request.flush({ loginEmail: 'ali@academy.app', centerName: 'Academy' });
  });

  it('requires parent details before submitting', () => {
    const { fixture, http, set } = render();
    set('parentName', ''); set('parentPhoneNumber', '');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
  });

  it('requires a name when contact details are filled', () => {
    const { fixture, http, set } = render();
    set('parentName', '');
    set('parentPhoneNumber', '01000000001');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    expect(fixture.nativeElement.textContent).toContain("Enter the parent's name");
  });

  it('rejects invalid student and parent mobile numbers', () => {
    const { fixture, http, set } = render();
    set('phoneNumber', '1234');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    set('phoneNumber', '٠١٠١٢٣٤٥٦٧٨');
    set('parentPhoneNumber', 'invalid');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    set('parentPhoneNumber', '12345678');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    // The Arabic hint itself puts a bidi mark before "+966"; copying it must still work.
    set('parentPhoneNumber', '‎+966 50 123 4567');
    fixture.componentInstance.submit();
    const request = http.expectOne((r) => r.method === 'POST');
    expect(request.request.body.parentPhoneNumber).toBe('‎+966 50 123 4567');
    request.flush({
      loginEmail: 'ali@academy.app', centerName: 'Academy', autoApproved: true,
      parentCredentialsSentWhatsApp: true,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('login details were sent');
  });

  it('tells a pending signup the parent login comes with approval', () => {
    const { fixture, http } = render();
    fixture.componentInstance.submit();
    http.expectOne((r) => r.method === 'POST').flush({
      loginEmail: 'ali@academy.app', centerName: 'Academy', autoApproved: false,
      parentCredentialsSentWhatsApp: false,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('once your teacher approves');
    expect(fixture.nativeElement.textContent).not.toContain('could not be sent on WhatsApp');
  });

  it('reports WhatsApp failure after an auto-approved registration', () => {
    const { fixture, http } = render();
    fixture.componentInstance.submit();
    http.expectOne((r) => r.method === 'POST').flush({
      loginEmail: 'ali@academy.app', centerName: 'Academy', autoApproved: true,
      parentCredentialsSentWhatsApp: false,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('could not be sent on WhatsApp');
  });
});
