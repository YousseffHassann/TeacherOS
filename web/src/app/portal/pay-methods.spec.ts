import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { I18n } from '../core/i18n';
import { PayerPaymentOptions, PaymentStatusInfo } from '../core/models';
import { PayMethods } from './pay-methods';
import { PayReturnPage } from './pay-return';

const KIOSK = { channel: 'Kiosk' as const, methods: ['Kiosk' as const] };
const KASHIER = { channel: 'Kashier' as const, methods: ['Card' as const, 'Wallet' as const] };
const PAYMOB = { channel: 'Paymob' as const, methods: ['Card' as const] };

describe('paying online', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ reference: 'ref-1' }) } } },
      ],
    });
    TestBed.inject(I18n).lang.set('en');
    http = TestBed.inject(HttpTestingController);
  });

  const text = (f: ComponentFixture<unknown>) => (f.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
  const find = <T extends HTMLElement>(f: ComponentFixture<unknown>, css: string) =>
    (f.nativeElement as HTMLElement).querySelector<T>(css)!;

  async function open(body: PayerPaymentOptions, lessonId: string | null = null) {
    const fixture = TestBed.createComponent(PayMethods);
    fixture.componentRef.setInput('lessonId', lessonId);
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('/portal/payments/options') && r.params.get('lessonId') === lessonId).flush(body);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  async function type(fixture: ComponentFixture<unknown>, css: string, value: string) {
    const input = find<HTMLInputElement>(fixture, css);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function tick(fixture: ComponentFixture<unknown>, css: string) {
    find(fixture, css).click();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('names the gateway only when two offer a hosted checkout', async () => {
    expect(text(await open({ options: [KASHIER, KIOSK], openKioskPayment: null }))).not.toContain('(Kashier)');
    const both = text(await open({ options: [PAYMOB, KASHIER, KIOSK], openKioskPayment: null }));
    expect(both).toContain('Card (Paymob)');
    expect(both).toContain('Card / Mobile wallet (Kashier)');
  });

  it('asks for a mobile number and consent before getting a kiosk code, then shows the code page', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = await open({ options: [KASHIER, KIOSK], openKioskPayment: null });
    const button = () => find<HTMLButtonElement>(fixture, 'button.wide');

    await tick(fixture, 'input[type=radio]:not(:checked)');
    await tick(fixture, 'input[name=pay-consent]');
    expect(button().disabled).toBe(true);
    await type(fixture, '#pay-mobile', '01012345678');
    expect(button().disabled).toBe(false);
    button().click();

    const request = http.expectOne((r) => r.url.endsWith('/portal/payments/create-intent'));
    expect(request.request.body).toEqual({
      studentId: null, consentAcknowledged: true, channel: 'Kiosk', mobileNumber: '01012345678',
    });
    request.flush({ reference: 'ref-1', checkoutUrl: null });
    expect(navigate).toHaveBeenCalledWith(['/pay/return'], { queryParams: { reference: 'ref-1' } });
  });

  it('buys a lesson through the store and shows why it failed', async () => {
    const fixture = await open({ options: [KASHIER], openKioskPayment: null }, 'lesson-1');
    await tick(fixture, 'input[name=pay-consent]');
    find(fixture, 'button.wide').click();

    const request = http.expectOne((r) => r.url.endsWith('/student-portal/store/lesson-1/checkout'));
    expect(request.request.body.channel).toBe('Kashier');
    request.flush({ detail: 'The payment gateway rejected the request (403).' }, { status: 502, statusText: 'Bad Gateway' });
    fixture.detectChanges();
    expect(text(fixture)).toContain('rejected the request (403)');
    expect(find<HTMLButtonElement>(fixture, 'button.wide').disabled).toBe(false);
  });

  it('warns about a kiosk code that is still unpaid', async () => {
    const fixture = await open({
      options: [KASHIER, KIOSK],
      openKioskPayment: { reference: 'old', code: '778899', amount: 50, currencyCode: 'EGP', expiresAtUtc: '2030-01-01T00:00:00Z' },
    });
    expect(find(fixture, '.open-code').textContent).toContain('778899');
    expect(find<HTMLAnchorElement>(fixture, '.open-code a').getAttribute('href')).toBe('/pay/return?reference=old');
  });

  describe('the status page', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => vi.useRealTimers());

    const status = (over: Partial<PaymentStatusInfo>): PaymentStatusInfo =>
      ({ reference: 'ref-1', status: 'Pending', amount: 50, currencyCode: 'EGP', paidAtUtc: null, ...over });
    const answer = (f: ComponentFixture<unknown>, over: Partial<PaymentStatusInfo>) => {
      http.expectOne((r) => r.url.endsWith('/ref-1/status')).flush(status(over));
      f.detectChanges();
    };

    it('keeps showing the kiosk code until it is paid', () => {
      const fixture = TestBed.createComponent(PayReturnPage);
      const soon = new Date(Date.now() + 3600_000).toISOString();
      answer(fixture, { kioskCode: '778899', kioskCodeExpiresAtUtc: soon });
      expect(find(fixture, '.kiosk-code').textContent).toContain('778899');

      vi.advanceTimersByTime(20000);
      answer(fixture, { status: 'Paid', kioskCode: '778899', kioskCodeExpiresAtUtc: soon });
      expect(text(fixture)).toContain('Payment received');
      vi.advanceTimersByTime(60000);
      http.expectNone((r) => r.url.endsWith('/ref-1/status'));
    });

    it('says so when the code has expired', () => {
      const fixture = TestBed.createComponent(PayReturnPage);
      answer(fixture, { kioskCode: '778899', kioskCodeExpiresAtUtc: '2020-01-01T00:00:00Z' });
      expect(text(fixture)).toContain('This code has expired');
      fixture.destroy();
      vi.advanceTimersByTime(60000);
      http.expectNone((r) => r.url.endsWith('/ref-1/status'));
    });
  });
});
