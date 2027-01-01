import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../core/auth.service';
import { I18n } from '../core/i18n';
import { Challenges } from './challenges';

describe('Group challenges', () => {
  function open(staff: boolean) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { hasRole: () => staff } },
      ],
    });
    TestBed.inject(I18n).lang.set('en');
    const fixture = TestBed.createComponent(Challenges);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    if (staff) http.expectOne((r) => r.url.endsWith('/groups')).flush({ items: [] });
    const list = () => http.expectOne((r) => r.method === 'GET' && r.url.endsWith('/challenges'));
    list().flush([
      {
        id: 'abc',
        title: 'Orbit',
        target: 50,
        reward: 'Pilot',
        groupName: 'A',
        scores: [{ studentId: 's', points: 50, name: 'Sara' }],
      },
    ]);
    fixture.detectChanges();
    return { fixture, http, list, root: fixture.nativeElement as HTMLElement };
  }
  it('shows earned titles without teacher controls', () => {
    const { root, http } = open(false);
    expect(root.textContent).toContain('Title earned');
    expect(root.querySelector('form')).toBeNull();
    expect(root.textContent).not.toContain('Close challenge');
    http.verify();
  });
  it('requires confirmation to close and refreshes the board', () => {
    const { fixture, http, list, root } = open(true);
    const click = (label: string) => {
      Array.from(root.querySelectorAll('button'))
        .find((b) => b.textContent.trim() === label)!
        .click();
      fixture.detectChanges();
    };
    click('Close challenge');
    http.expectNone((r) => r.method === 'POST');
    click('Confirm close');
    http.expectOne((r) => r.method === 'POST' && r.url.endsWith('/abc/close')).flush(null);
    list().flush([]);
    fixture.detectChanges();
    expect(root.textContent).not.toContain('Orbit');
    http.verify();
  });
});
