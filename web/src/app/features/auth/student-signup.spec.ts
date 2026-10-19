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
    return { fixture, http, set };
  }

  it('sends parent contact details and selected relationship with signup', () => {
    const { fixture, http, set } = render();
    set('parentName', ' Mohamed Hassan ');
    set('parentPhoneNumber', ' 01000000001 ');
    set('parentEmail', 'parent@example.com');
    set('parentRelationship', 'Father');
    fixture.componentInstance.submit();
    const request = http.expectOne((r) => r.method === 'POST');
    expect(request.request.body).toMatchObject({
      parentName: 'Mohamed Hassan', parentPhoneNumber: '01000000001',
      parentEmail: 'parent@example.com', parentRelationship: 'Father',
    });
    request.flush({ loginEmail: 'ali@academy.app', centerName: 'Academy' });
  });

  it('keeps parent details optional', () => {
    const { fixture, http } = render();
    fixture.componentInstance.submit();
    const request = http.expectOne((r) => r.method === 'POST');
    expect(request.request.body).toMatchObject({ parentName: null, parentPhoneNumber: null, parentEmail: null });
    request.flush({ loginEmail: 'ali@academy.app', centerName: 'Academy' });
  });

  it('requires a name when contact details are filled and rejects invalid email', () => {
    const { fixture, http, set } = render();
    set('parentPhoneNumber', '01000000001');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    expect(fixture.nativeElement.textContent).toContain("Enter the parent's name");
    set('parentName', 'Mohamed Hassan');
    set('parentEmail', 'invalid-email');
    fixture.componentInstance.submit();
    http.expectNone((r) => r.method === 'POST');
    expect(fixture.nativeElement.textContent).toContain('Enter a valid email address.');
  });
});
