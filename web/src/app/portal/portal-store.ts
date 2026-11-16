import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LessonStoreApi } from '../core/api.services';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, LessonOffer } from '../core/models';
import { LessonCover } from '../features/lessons/lesson-cover';

/** Reads the most useful message out of an API error. */
function problemText(response: HttpErrorResponse, fallback: string): string {
  const problem = response.error as ApiProblem | null;
  const field = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
  return field ?? problem?.detail ?? fallback;
}

/**
 * "Have a code?" — redeems a printed unlock card and opens the lesson it belongs to.
 * Shared by the store page and each lesson's enroll page.
 */
@Component({
  selector: 'app-redeem-code',
  imports: [FormsModule, TPipe],
  template: `
    <form class="redeem" (ngSubmit)="redeem()">
      <label for="lesson-code"><strong>🎟️ {{ 'store.haveCode' | t }}</strong> <span class="muted">{{ 'store.codeHint' | t }}</span></label>
      <div class="inline">
        <input id="lesson-code" name="code" dir="ltr" autocomplete="off" autocapitalize="characters" spellcheck="false"
               placeholder="ABCDE-FGHJK" maxlength="40" [(ngModel)]="code" />
        <button class="btn" type="submit" [disabled]="busy() || code.trim().length < 10">{{ 'store.redeem' | t }}</button>
      </div>
      @if (error()) { <p class="err" role="alert">{{ error() }}</p> }
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .redeem { display: grid; gap: 0.45rem; }
    .inline { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    input { flex: 1 1 200px; min-width: 0; font: 700 1.05rem ui-monospace, Consolas, monospace; letter-spacing: 0.08em; text-transform: uppercase; }
    .err { color: var(--danger, #b42318); margin: 0; }
  `,
})
export class RedeemCodeForm {
  private readonly api = inject(LessonStoreApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  protected code = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected redeem(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.redeem(this.code).subscribe({
      next: (result) => void this.router.navigate(['/portal/lessons', result.lessonId]),
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(problemText(response, this.i18n.t('common.error')));
      },
    });
  }
}

/** The lessons on sale: each one a course of its own, enrolled in online or with a code. */
@Component({
  selector: 'app-portal-store',
  imports: [RouterLink, DecimalPipe, TPipe, LessonCover, RedeemCodeForm],
  template: `
    <h1>{{ 'store.title' | t }}</h1>
    <p class="muted">{{ 'store.intro' | t }}</p>

    <div class="card code-card"><app-redeem-code /></div>

    @if (offers(); as list) {
      <div class="grid">
        @for (o of list; track o.lessonId) {
          <a class="card offer" [routerLink]="['/portal/store', o.lessonId]">
            <app-lesson-cover [posterUrl]="o.posterUrl" [title]="o.title" [seed]="o.lessonId" [kicker]="o.courseTitle">
              <span class="price">{{ o.price | number: '1.0-2' }} {{ o.currencyCode }}</span>
            </app-lesson-cover>
            <div class="body">
              <h3>{{ o.title }}</h3>
              <p class="muted small">
                <span class="chip">{{ o.courseTitle }}</span>
                @if (o.inMyCourses) { <span class="chip mine">{{ 'store.fromYourCourse' | t }}</span> }
              </p>
              <p class="muted small">
                @if (o.videoCount) { 🎬 {{ o.videoCount }} {{ 'store.videos' | t }} · }
                @if (o.fileCount) { 📎 {{ o.fileCount }} {{ 'store.files' | t }} · }
                @if (o.accessDays) { ⏳ {{ o.accessDays }} {{ 'store.days' | t }} } @else { ♾ {{ 'store.forever' | t }} }
              </p>
              <span class="btn btn-small">{{ 'store.enroll' | t }}</span>
            </div>
          </a>
        } @empty {
          <p class="muted">{{ 'store.empty' | t }}</p>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .code-card { margin: 1rem 0; border-style: dashed; }
    .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 230px), 1fr)); gap: 1rem; }
    .offer { color: inherit; padding: 0; overflow: hidden; display: flex; flex-direction: column; transition: transform 0.15s ease, border-color 0.15s ease; }
    .offer:hover { border-color: var(--brand); transform: translateY(-2px); }
    .body { padding: 0.8rem 0.95rem 0.95rem; display: grid; gap: 0.35rem; }
    .body h3, .body p { margin: 0; }
    .body h3 { font-size: 1.02rem; }
    .small { font-size: 0.82rem; }
    .chip { display: inline-block; font-size: 0.72rem; font-weight: 700; color: var(--brand); background: var(--brand-soft); padding: 0.1rem 0.5rem; border-radius: 6px; margin-inline-end: 0.3rem; }
    .chip.mine { color: var(--ok, #1a7f37); background: rgba(26, 127, 55, 0.12); }
    .price {
      position: absolute; top: 0.6rem; inset-inline-end: 0.6rem; z-index: 1; background: var(--brand); color: var(--on-brand);
      font-weight: 800; font-size: 0.85rem; padding: 0.2rem 0.6rem; border-radius: 8px; box-shadow: 0 2px 8px rgb(0 0 0 / 0.25);
    }
    .btn-small { padding: 0.3rem 0.8rem; font-size: 0.85rem; justify-self: start; }
  `,
})
export class PortalStorePage {
  private readonly api = inject(LessonStoreApi);
  protected readonly offers = signal<LessonOffer[] | null>(null);

  constructor() {
    this.api.offers().subscribe({ next: (list) => this.offers.set(list), error: () => this.offers.set([]) });
  }
}

/** One lesson's enroll page: what is inside, the price, and two ways in — pay online or a code. */
@Component({
  selector: 'app-portal-lesson-offer',
  imports: [RouterLink, DatePipe, DecimalPipe, FormsModule, TPipe, LessonCover, RedeemCodeForm],
  template: `
    @if (offer(); as o) {
      <div class="hero card">
        <app-lesson-cover [posterUrl]="o.posterUrl" [title]="o.title" [seed]="o.lessonId" [kicker]="o.courseTitle" ratio="3 / 1" />
      </div>
      <div class="layout">
        <div class="card">
          <span class="chip">{{ o.courseTitle }}@if (o.topic) { · {{ o.topic }} }</span>
          <h1>{{ o.title }}</h1>
          @if (o.lessonDateUtc) { <p class="muted">{{ o.lessonDateUtc | date: 'fullDate' }}</p> }
          @if (o.description) { <p class="desc">{{ o.description }}</p> }
          <h3>{{ 'store.whatsInside' | t }}</h3>
          <ul class="inside">
            @if (o.videoCount) { <li>🎬 {{ o.videoCount }} {{ 'store.videos' | t }}</li> }
            @if (o.fileCount) { <li>📎 {{ o.fileCount }} {{ 'store.files' | t }}</li> }
            <li>@if (o.accessDays) { ⏳ {{ 'store.accessFor' | t }} {{ o.accessDays }} {{ 'store.days' | t }} } @else { ♾ {{ 'store.forever' | t }} }</li>
          </ul>
          <a class="btn btn-outline" routerLink="/portal/store">{{ 'store.back' | t }}</a>
        </div>

        <div class="card buy">
          @if (o.isOwned) {
            <div class="owned">✓ {{ 'store.owned' | t }}</div>
            @if (o.accessExpiresAtUtc) { <p class="muted">{{ 'store.accessUntil' | t }} {{ o.accessExpiresAtUtc | date: 'mediumDate' }}</p> }
            <a class="btn" [routerLink]="['/portal/lessons', o.lessonId]">{{ 'store.openLesson' | t }}</a>
          } @else {
            <div class="amount">{{ o.price | number: '1.0-2' }} <small>{{ o.currencyCode }}</small></div>
            @if (o.canPayOnline) {
              <label class="consent">
                <input type="checkbox" [(ngModel)]="consent" />
                <span>{{ 'opay.consent' | t }}</span>
              </label>
              <button class="btn btn-primary wide" [disabled]="!consent || paying()" (click)="pay(o)">
                {{ (paying() ? 'opay.redirecting' : 'store.payOnline') | t }}
              </button>
              @if (error()) { <p class="err" role="alert">{{ error() }}</p> }
              <div class="or"><span>{{ 'store.or' | t }}</span></div>
            } @else {
              <p class="muted">{{ 'store.payUnavailable' | t }}</p>
            }
            <app-redeem-code />
          }
        </div>
      </div>
    } @else if (missing()) {
      <p class="muted">{{ 'store.empty' | t }}</p>
      <a class="btn btn-outline" routerLink="/portal/store">{{ 'store.back' | t }}</a>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .hero { padding: 0; overflow: hidden; margin-bottom: 1rem; }
    .layout { display: grid; grid-template-columns: minmax(0, 1.6fr) minmax(0, 1fr); gap: 1rem; align-items: start; }
    @media (max-width: 760px) { .layout { grid-template-columns: 1fr; } }
    h1 { margin: 0.4rem 0 0.2rem; }
    .chip { display: inline-block; font-size: 0.75rem; font-weight: 700; color: var(--brand); background: var(--brand-soft); padding: 0.12rem 0.55rem; border-radius: 6px; }
    .desc { white-space: pre-wrap; }
    .inside { padding-inline-start: 1.1rem; margin: 0 0 1rem; display: grid; gap: 0.25rem; }
    .buy { display: grid; gap: 0.8rem; }
    .amount { font-size: 2.3rem; font-weight: 800; line-height: 1.1; }
    .amount small { font-size: 1rem; color: var(--muted); }
    .consent { display: flex; gap: 0.55rem; align-items: flex-start; font-size: 0.86rem; cursor: pointer; }
    .consent input { margin-top: 0.2rem; }
    .wide { width: 100%; }
    .err { color: var(--danger, #b42318); margin: 0; }
    .or { display: flex; align-items: center; gap: 0.6rem; color: var(--muted); font-size: 0.85rem; }
    .or::before, .or::after { content: ''; flex: 1; border-top: 1px solid var(--line); }
    .owned { font-size: 1.3rem; font-weight: 800; color: var(--ok, #1a7f37); }
  `,
})
export class PortalLessonOfferPage {
  readonly id = input.required<string>();
  private readonly api = inject(LessonStoreApi);
  private readonly i18n = inject(I18n);
  protected readonly offer = signal<LessonOffer | null>(null);
  protected readonly missing = signal(false);
  protected readonly paying = signal(false);
  protected readonly error = signal<string | null>(null);
  protected consent = false;

  constructor() {
    effect(() => {
      this.offer.set(null);
      this.missing.set(false);
      this.api.offer(this.id()).subscribe({ next: (o) => this.offer.set(o), error: () => this.missing.set(true) });
    });
  }

  protected pay(o: LessonOffer): void {
    this.paying.set(true);
    this.error.set(null);
    this.api.checkout(o.lessonId, this.consent).subscribe({
      // Off to the gateway's hosted checkout; it returns to /pay/return?reference=…
      next: (intent) => (window.location.href = intent.checkoutUrl),
      error: (response: HttpErrorResponse) => {
        this.paying.set(false);
        this.error.set(problemText(response, this.i18n.t('common.error')));
      },
    });
  }
}
