import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LessonSalesApi, StudentsApi } from '../../core/api.services';
import { AuthService } from '../../core/auth.service';
import { CenterIdentity } from '../../core/center-identity';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, LessonAccessMode, LessonBuyer, LessonCode, LessonSales, StudentListItem } from '../../core/models';

/**
 * Staff panel that turns a lesson into a course of its own: how students get in (its groups,
 * its groups plus buyers, or buyers only), the price and access window, who enrolled and how,
 * enrolling a student at the desk, and batches of printable single-use unlock codes.
 */
@Component({
  selector: 'app-lesson-sales',
  imports: [FormsModule, DatePipe, DecimalPipe, RouterLink, TPipe],
  template: `
    <div class="card section">
      <h3>💳 {{ 'sell.title' | t }}</h3>
      <p class="muted hint">{{ 'sell.intro' | t }}</p>

      <div class="modes" role="radiogroup" [attr.aria-label]="'sell.title' | t">
        @for (m of modes; track m) {
          <label class="mode" [class.on]="mode() === m">
            <input type="radio" name="sale-mode" [value]="m" [checked]="mode() === m" (change)="mode.set(m)" />
            <strong>{{ 'sell.mode.' + m | t }}</strong>
            <span class="muted">{{ 'sell.mode.' + m + 'Hint' | t }}</span>
          </label>
        }
      </div>

      @if (mode() !== 'Groups') {
        <div class="row">
          <div class="field">
            <label for="sale-price">{{ 'sell.price' | t }} (EGP)</label>
            <input id="sale-price" type="number" min="1" dir="ltr" [(ngModel)]="price" />
          </div>
          <div class="field">
            <label for="sale-online-price">{{ 'sell.onlinePrice' | t }} (EGP)</label>
            <input id="sale-online-price" type="number" min="1" dir="ltr" [(ngModel)]="onlinePrice" />
            <small class="muted">{{ 'sell.onlinePriceHint' | t }}</small>
          </div>
          <div class="field">
            <label for="sale-access">{{ 'sell.access' | t }}</label>
            <div class="inline">
              <select id="sale-access" [(ngModel)]="limited">
                <option [ngValue]="false">{{ 'sell.forever' | t }}</option>
                <option [ngValue]="true">{{ 'sell.limited' | t }}</option>
              </select>
              @if (limited) {
                <input type="number" min="1" max="3650" dir="ltr" class="days" [(ngModel)]="days" />
                <span>{{ 'sell.days' | t }}</span>
              }
            </div>
          </div>
        </div>
      }
      <div class="inline">
        <button class="btn" [disabled]="saving()" (click)="save()">{{ (saving() ? 'common.saving' : 'common.save') | t }}</button>
        @if (saved()) { <span class="ok">✓ {{ 'sell.saved' | t }}</span> }
      </div>
      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }

      @if (sales(); as s) {
        @if (s.accessMode !== 'Groups') {
          @if (!published()) { <p class="note">{{ 'sell.unpublished' | t }}</p> }
          @if (!s.canSellOnline && ownsPayments) {
            <p class="note">{{ 'sell.noOnline' | t }} <a routerLink="/settings/payments">{{ 'sell.setupOnline' | t }}</a></p>
          }

          <div class="stats">
            <div><b>{{ s.activeCount }}</b><span>{{ 'sell.statEnrolled' | t }}</span></div>
            <div><b>{{ s.revenue | number: '1.0-2' }}</b><span>{{ 'sell.statRevenue' | t }} ({{ s.currencyCode }})</span></div>
            <div><b>{{ s.codesRedeemed }}/{{ s.codesTotal }}</b><span>{{ 'sell.statCodes' | t }}</span></div>
          </div>

          <div class="share">
            <label for="share-link">{{ 'sell.shareLink' | t }}</label>
            <div class="inline">
              <input id="share-link" readonly dir="ltr" [value]="shareUrl()" (focus)="$any($event.target).select()" />
              <button class="btn btn-outline btn-small" (click)="copy(shareUrl(), 'link')">
                {{ (copied() === 'link' ? 'sell.copied' : 'sell.copy') | t }}
              </button>
            </div>
            <small class="muted">{{ 'sell.shareHint' | t }}</small>
          </div>
        }

        <div class="tabs" role="tablist">
          <button role="tab" [attr.aria-selected]="tab() === 'students'" [class.on]="tab() === 'students'" (click)="tab.set('students')">
            {{ 'sell.tabStudents' | t }} ({{ s.buyers.length }})
          </button>
          <button role="tab" [attr.aria-selected]="tab() === 'codes'" [class.on]="tab() === 'codes'" (click)="openCodes()">
            {{ 'sell.tabCodes' | t }} ({{ s.codesTotal }})
          </button>
        </div>

        @if (tab() === 'students') {
          <div class="enroll">
            <input type="search" [placeholder]="'sell.findStudent' | t" [ngModel]="query()" (ngModelChange)="onSearch($event)" />
            @if (!picked() && results().length) {
              <ul class="results">
                @for (st of results(); track st.id) {
                  <li>
                    <button class="link" (click)="pick(st)">{{ i18n.name(st.fullName, st.fullNameAr) }}</button>
                    @if (st.isOnlineOnly) { <span class="badge">{{ 'students.onlineBadge' | t }}</span> }
                  </li>
                }
              </ul>
            }
            @if (picked(); as p) {
              <div class="row picked">
                <strong>{{ i18n.name(p.fullName, p.fullNameAr) }}
                  @if (p.isOnlineOnly) { <span class="badge">{{ 'students.onlineBadge' | t }}</span> }
                </strong>
                <div class="field">
                  <label for="enroll-amount">{{ 'sell.amount' | t }}</label>
                  <input id="enroll-amount" type="number" min="0" dir="ltr" [(ngModel)]="amount" />
                  <small class="muted">{{ 'sell.amountHint' | t }}</small>
                </div>
                <div class="field">
                  <label for="enroll-method">{{ 'pay.method' | t }}</label>
                  <select id="enroll-method" [(ngModel)]="method">
                    <option value="Cash">{{ 'pay.cash' | t }}</option>
                    <option value="Wallet">{{ 'pay.wallet' | t }}</option>
                    <option value="BankTransfer">{{ 'pay.transfer' | t }}</option>
                  </select>
                </div>
                <div class="inline">
                  <button class="btn" [disabled]="busy()" (click)="enroll(p)">{{ 'sell.enroll' | t }}</button>
                  <button class="btn btn-outline" (click)="picked.set(null)">{{ 'common.cancel' | t }}</button>
                </div>
              </div>
            }
          </div>

          @for (b of s.buyers; track b.enrollmentId) {
            <div class="buyer" [class.off]="!b.isActive">
              <div>
                <strong>{{ i18n.name(b.studentName, b.studentNameAr) }}</strong>
                @if (b.studentCode) { <span class="muted"> #{{ b.studentCode }}</span> }
                @if (b.isOnlineOnly) { <span class="badge">{{ 'students.onlineBadge' | t }}</span> }
                <div class="muted small">
                  {{ 'sell.source.' + b.source | t }}
                  @if (b.amountPaid) { · {{ b.amountPaid | number: '1.0-2' }} {{ s.currencyCode }} }
                  · {{ b.enrolledAtUtc | date: 'mediumDate' }}
                  @if (b.expiresAtUtc) { → {{ b.expiresAtUtc | date: 'mediumDate' }} }
                </div>
              </div>
              <div class="inline">
                <span class="badge" [class.badge-ok]="b.isActive" [class.badge-off]="!b.isActive">{{ status(b) | t }}</span>
                @if (b.isActive) {
                  <button class="btn btn-outline btn-small danger" (click)="revoke(b)">{{ 'sell.revoke' | t }}</button>
                }
              </div>
            </div>
          } @empty {
            <p class="muted">{{ 'sell.noBuyers' | t }}</p>
          }
        } @else {
          <p class="muted hint">{{ 'sell.codesHint' | t }}</p>
          <div class="row">
            <div class="field">
              <label for="code-count">{{ 'sell.codeCount' | t }}</label>
              <input id="code-count" type="number" min="1" max="500" dir="ltr" class="days" [(ngModel)]="codeCount" />
            </div>
            <div class="field grow">
              <label for="code-label">{{ 'sell.codeLabel' | t }}</label>
              <input id="code-label" maxlength="100" [(ngModel)]="codeLabel" />
            </div>
            <button class="btn" [disabled]="busy()" (click)="generate()">{{ 'sell.generate' | t }}</button>
          </div>

          @if (unused().length) {
            <div class="inline">
              <button class="btn btn-outline btn-small" (click)="print()">🖨 {{ 'sell.print' | t }} ({{ unused().length }})</button>
              <button class="btn btn-outline btn-small" (click)="copy(unusedText(), 'codes')">
                {{ (copied() === 'codes' ? 'sell.copied' : 'sell.copyUnused') | t }}
              </button>
            </div>
          }
          @for (c of codes() ?? []; track c.id) {
            <div class="buyer" [class.off]="c.redeemedAtUtc">
              <div>
                <code dir="ltr">{{ c.code }}</code>
                @if (c.label) { <span class="muted small"> · {{ c.label }}</span> }
              </div>
              <div class="inline small">
                @if (c.redeemedAtUtc) {
                  <span class="muted">{{ 'sell.usedBy' | t }} {{ i18n.name(c.redeemedByName, c.redeemedByNameAr) }} · {{ c.redeemedAtUtc | date: 'mediumDate' }}</span>
                } @else {
                  <span class="badge badge-ok">{{ 'sell.available' | t }}</span>
                  <button class="btn btn-outline btn-small danger" [attr.aria-label]="'common.delete' | t" (click)="deleteCode(c)">✕</button>
                }
              </div>
            </div>
          } @empty {
            <p class="muted">{{ codes() ? ('sell.noCodes' | t) : ('common.loading' | t) }}</p>
          }
        }
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .hint { margin-top: -0.3rem; }
    .modes { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 190px), 1fr)); gap: 0.6rem; margin: 0.8rem 0; }
    .mode { display: grid; gap: 0.2rem; padding: 0.7rem 0.8rem; border: 1px solid var(--line); border-radius: 10px; cursor: pointer; }
    .mode.on { border-color: var(--brand); background: var(--brand-soft); }
    .mode input { position: absolute; opacity: 0; pointer-events: none; }
    .mode:has(input:focus-visible) { outline: 2px solid var(--brand); outline-offset: 2px; }
    .mode span { font-size: 0.82rem; }
    .row { display: flex; flex-wrap: wrap; gap: 0.8rem; align-items: flex-end; margin-bottom: 0.8rem; }
    .field { display: grid; gap: 0.25rem; }
    .grow { flex: 1 1 200px; }
    .inline { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .days { width: 6rem; }
    .ok { color: var(--ok, #1a7f37); font-weight: 600; }
    .note { background: var(--raised); border-radius: 8px; padding: 0.55rem 0.75rem; font-size: 0.88rem; }
    .stats { display: grid; grid-template-columns: repeat(3, 1fr); gap: 0.6rem; margin: 1rem 0; }
    .stats div { display: grid; text-align: center; padding: 0.6rem; border-radius: 10px; background: var(--raised); }
    .stats b { font-size: 1.35rem; }
    .stats span { font-size: 0.78rem; color: var(--muted); }
    .share { display: grid; gap: 0.3rem; margin-bottom: 1rem; }
    .share input { flex: 1 1 260px; min-width: 0; }
    .tabs { display: flex; gap: 0.3rem; border-bottom: 1px solid var(--line); margin: 0.6rem 0 0.8rem; }
    .tabs button { background: none; border: 0; border-bottom: 2px solid transparent; padding: 0.5rem 0.8rem; color: var(--muted); font: inherit; cursor: pointer; }
    .tabs button.on { color: var(--brand); border-bottom-color: var(--brand); font-weight: 700; }
    .enroll { display: grid; gap: 0.5rem; margin-bottom: 0.8rem; }
    .results { list-style: none; margin: 0; padding: 0.3rem; border: 1px solid var(--line); border-radius: 8px; }
    .link { background: none; border: 0; padding: 0.35rem 0.4rem; color: var(--brand); cursor: pointer; font: inherit; width: 100%; text-align: start; }
    .picked { padding: 0.7rem; border: 1px dashed var(--brand); border-radius: 10px; }
    .buyer { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; flex-wrap: wrap; padding: 0.55rem 0; border-bottom: 1px solid var(--line); }
    .buyer.off { opacity: 0.6; }
    .small { font-size: 0.82rem; }
    code { font-size: 1rem; font-weight: 700; letter-spacing: 0.08em; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
  `,
})
export class LessonSalesPanel {
  readonly lessonId = input.required<string>();
  readonly lessonTitle = input.required<string>();
  readonly published = input(true);

  private readonly api = inject(LessonSalesApi);
  private readonly studentsApi = inject(StudentsApi);
  private readonly dialog = inject(DialogService);
  private readonly center = inject(CenterIdentity);
  protected readonly i18n = inject(I18n);
  /** A platform admin has no center of its own, so the online-payment state says nothing to it. */
  protected readonly ownsPayments = inject(AuthService).hasRole('Teacher', 'CenterAdmin');

  protected readonly modes: LessonAccessMode[] = ['Groups', 'GroupsOrPurchase', 'PurchaseOnly'];
  protected readonly sales = signal<LessonSales | null>(null);
  protected readonly mode = signal<LessonAccessMode>('Groups');
  protected price: number | null = null;
  protected onlinePrice: number | null = null;
  protected limited = false;
  protected days = 30;
  protected readonly saving = signal(false);
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly tab = signal<'students' | 'codes'>('students');
  protected readonly copied = signal<string | null>(null);

  protected readonly query = signal('');
  protected readonly results = signal<StudentListItem[]>([]);
  protected readonly picked = signal<StudentListItem | null>(null);
  protected amount: number | null = null;
  protected method = 'Cash';
  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly codes = signal<LessonCode[] | null>(null);
  protected codeCount = 20;
  protected codeLabel = '';
  protected readonly unused = computed(() => (this.codes() ?? []).filter((c) => !c.redeemedAtUtc));
  protected readonly shareUrl = computed(() => `${location.origin}/portal/store/${this.lessonId()}`);

  constructor() {
    effect(() => {
      const id = this.lessonId();
      this.codes.set(null);
      this.api.get(id).subscribe({ next: (s) => this.load(s), error: (e) => this.fail(e) });
    });
    if (!this.center.branding()) this.center.refresh(); // the printed cards carry the center name
  }

  private load(s: LessonSales): void {
    this.sales.set(s);
    this.mode.set(s.accessMode);
    this.price = s.price;
    this.onlinePrice = s.onlinePrice;
    this.limited = s.accessDays != null;
    this.days = s.accessDays ?? 30;
  }

  protected save(): void {
    this.error.set(null);
    this.saving.set(true);
    const selling = this.mode() !== 'Groups';
    this.api
      .update(
        this.lessonId(),
        this.mode(),
        selling || this.price ? this.price : null,
        selling && this.limited ? this.days : null,
        this.onlinePrice && this.onlinePrice > 0 ? this.onlinePrice : null,
      )
      .subscribe({
        next: (s) => {
          this.load(s);
          this.saving.set(false);
          this.saved.set(true);
          setTimeout(() => this.saved.set(false), 2500);
        },
        error: (e) => {
          this.saving.set(false);
          this.fail(e);
        },
      });
  }

  protected onSearch(value: string): void {
    this.query.set(value);
    this.picked.set(null);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    const term = value.trim();
    if (term.length < 2) {
      this.results.set([]);
      return;
    }
    this.searchTimer = setTimeout(
      () => this.studentsApi.list(1, 8, term).subscribe({ next: (page) => this.results.set(page.items), error: () => {} }),
      250,
    );
  }

  protected pick(student: StudentListItem): void {
    this.picked.set(student);
    const s = this.sales();
    this.amount = (student.isOnlineOnly ? (s?.onlinePrice ?? s?.price) : s?.price) ?? 0;
  }

  protected enroll(student: StudentListItem): void {
    this.busy.set(true);
    this.error.set(null);
    const amount = this.amount && this.amount > 0 ? this.amount : null;
    this.api.enroll(this.lessonId(), student.id, amount, amount ? this.method : null).subscribe({
      next: (s) => {
        this.load(s);
        this.busy.set(false);
        this.picked.set(null);
        this.query.set('');
        this.results.set([]);
      },
      error: (e) => {
        this.busy.set(false);
        this.fail(e);
      },
    });
  }

  protected async revoke(buyer: LessonBuyer): Promise<void> {
    const ok = await this.dialog.confirm({
      message: `${this.i18n.name(buyer.studentName, buyer.studentNameAr)} — ${this.i18n.t('sell.revokeConfirm')}`,
      danger: true,
    });
    if (!ok) return;
    this.api.revoke(this.lessonId(), buyer.enrollmentId).subscribe({ next: (s) => this.load(s), error: (e) => this.fail(e) });
  }

  protected status(b: LessonBuyer): string {
    return b.revokedAtUtc ? 'sell.revoked' : b.isActive ? 'sell.active' : 'sell.expired';
  }

  protected openCodes(): void {
    this.tab.set('codes');
    if (!this.codes()) this.loadCodes();
  }

  private loadCodes(): void {
    this.api.codes(this.lessonId()).subscribe({ next: (c) => this.codes.set(c), error: (e) => this.fail(e) });
  }

  protected generate(): void {
    const count = Math.trunc(Number(this.codeCount));
    if (!(count >= 1 && count <= 500)) return;
    this.busy.set(true);
    this.error.set(null);
    this.api.generateCodes(this.lessonId(), count, this.codeLabel.trim() || null).subscribe({
      next: () => {
        this.busy.set(false);
        this.codeLabel = '';
        this.loadCodes();
        this.api.get(this.lessonId()).subscribe((s) => this.sales.set(s));
      },
      error: (e) => {
        this.busy.set(false);
        this.fail(e);
      },
    });
  }

  protected async deleteCode(code: LessonCode): Promise<void> {
    if (!(await this.dialog.confirm({ message: `${code.code} — ${this.i18n.t('sell.deleteCodeConfirm')}`, danger: true }))) return;
    this.api.deleteCode(this.lessonId(), code.id).subscribe({
      next: () => {
        this.codes.set((this.codes() ?? []).filter((c) => c.id !== code.id));
        this.api.get(this.lessonId()).subscribe((s) => this.sales.set(s));
      },
      error: (e) => this.fail(e),
    });
  }

  protected unusedText(): string {
    return this.unused().map((c) => c.code).join('\n');
  }

  protected copy(text: string, key: string): void {
    void navigator.clipboard?.writeText(text).then(() => {
      this.copied.set(key);
      setTimeout(() => this.copied.set(null), 2000);
    });
  }

  /** Opens a print sheet of scratch-card style unlock cards: center, lesson, price, code, how to redeem. */
  protected print(): void {
    const b = this.center.branding();
    const center = esc(this.i18n.name(b?.centerName, b?.centerNameAr));
    const title = esc(this.lessonTitle());
    const s = this.sales();
    const price = s?.price ? `${s.price} ${s.currencyCode}` : '';
    const how = esc(this.i18n.t('sell.cardHowTo'));
    const site = esc(location.host);
    const dir = this.i18n.isRtl() ? 'rtl' : 'ltr';
    const cards = this.unused()
      .map(
        (c) => `<div class="c"><div class="h"><span>${center}</span><span>${esc(price)}</span></div>
<div class="t">${title}</div><div class="k">${esc(c.code)}</div><div class="f">${how}<br>${site}</div></div>`,
      )
      .join('');
    const win = window.open('', '_blank');
    if (!win) return;
    win.document.write(`<!doctype html><html dir="${dir}"><head><meta charset="utf-8"><title>${title}</title><style>
body{font-family:system-ui,'Segoe UI',Tahoma,sans-serif;margin:12mm}.g{display:grid;grid-template-columns:repeat(3,1fr);gap:4mm}
.c{border:1.5px dashed #555;border-radius:3mm;padding:3mm 4mm;break-inside:avoid;display:grid;gap:1.5mm}
.h{display:flex;justify-content:space-between;font-size:9pt;font-weight:700}.t{font-size:10pt}
.k{font:700 15pt/1.4 ui-monospace,Consolas,monospace;letter-spacing:.12em;text-align:center;direction:ltr;border:1px solid #bbb;border-radius:2mm;padding:1mm 0}
.f{font-size:7.5pt;color:#444}</style></head><body><div class="g">${cards}</div>
<script>window.onload=function(){window.print()}<\/script></body></html>`);
    win.document.close();
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    const field = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
    this.error.set(field ?? problem?.detail ?? this.i18n.t('common.error'));
  }
}

function esc(value: string): string {
  return value.replace(/[&<>"']/g, (ch) => `&#${ch.charCodeAt(0)};`);
}
