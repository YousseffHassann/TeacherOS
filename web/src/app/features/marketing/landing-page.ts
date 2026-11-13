import { Component, computed, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Brand } from '../../core/brand';
import { I18n } from '../../core/i18n';
import { ThemeService } from '../../core/theme';
import { DEMO_WHATSAPP, LANDING } from './landing-content';
import { LandingStage } from './landing-stage';

/**
 * The public front page at "/" for visitors who are not signed in (signed-in users are
 * bounced to their own home by the guest guard). Everything on it is a shipped feature;
 * the two calls to action are Sign in and Create your center — registration creates the
 * tenant and waits for platform approval, so it is described as exactly that, not as a
 * "demo". Styled with the app's own tokens so it is unmistakably the same product.
 */
@Component({
  selector: 'app-landing',
  imports: [RouterLink, Brand, LandingStage],
  template: `
    <header class="topbar">
      <div class="wrap">
        <a routerLink="/" class="logo" aria-label="Muthabr"><app-brand size="md" /></a>
        <span class="spacer"></span>
        <button type="button" class="chip" (click)="i18n.toggle()">{{ c().other }}</button>
        <button type="button" class="chip" (click)="theme.toggle()" [attr.aria-label]="theme.isDark() ? 'Light' : 'Dark'">
          {{ theme.isDark() ? '☀️' : '🌙' }}
        </button>
        <a class="btn btn-outline sm" routerLink="/login">{{ c().nav.signIn }}</a>
        <a class="btn sm" routerLink="/register">{{ c().nav.create }}</a>
      </div>
    </header>

    <main>
      <section class="hero">
        <div class="wrap two">
          <div>
            <p class="eyebrow">{{ c().hero.eyebrow }}</p>
            <h1>{{ c().hero.h1 }}</h1>
            <p class="sub">{{ c().hero.sub }}</p>
            <div class="cta">
              <a class="btn lg" routerLink="/register">{{ c().hero.cta1 }}</a>
              <a class="btn btn-outline lg wa" [href]="waLink()" target="_blank" rel="noopener"><span class="wa-dot" aria-hidden="true"></span>{{ c().nav.demo }}</a>
            </div>
            <button type="button" class="textlink" (click)="scrollTo('features')">{{ c().hero.cta2 }} ↓</button>
            <p class="note muted">{{ c().hero.note }}</p>
          </div>

          <app-landing-stage [hero]="c().hero" />
        </div>
      </section>

      <section class="band">
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().day.eyebrow }}</p>
            <h2>{{ c().day.h2 }}</h2>
            <p class="muted">{{ c().day.p }}</p>
          </div>
          <div class="steps">
            @for (s of c().day.steps; track s[0]) {
              <div class="step"><div class="t">{{ s[0] }}</div><h4>{{ s[1] }}</h4><p>{{ s[2] }}</p></div>
            }
          </div>
        </div>
      </section>

      <section>
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().pa.eyebrow }}</p>
            <h2>{{ c().pa.h2 }}</h2>
          </div>
          <div class="pa">
            @for (r of c().pa.rows; track r[0]) {
              <div class="pa-row"><div class="pa-pain">{{ r[0] }}</div><div class="pa-fix" [innerHTML]="r[1]"></div></div>
            }
          </div>
        </div>
      </section>

      <section id="features">
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().cat.eyebrow }}</p>
            <h2>{{ c().cat.h2 }}</h2>
            <p class="muted">{{ c().cat.p }}</p>
          </div>
          <div class="cat">
            @for (g of c().cat.groups; track g[0]) {
              <div class="feat">
                <h3>{{ g[0] }}</h3>
                <ul>
                  @for (item of g[1]; track $index) { <li [innerHTML]="item"></li> }
                </ul>
              </div>
            }
          </div>
        </div>
      </section>

      <section class="band">
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().portals.eyebrow }}</p>
            <h2>{{ c().portals.h2 }}</h2>
          </div>
          <div class="portals">
            @for (p of c().portals.list; track p[0]; let i = $index) {
              <div class="portal card" [class.lead]="i === 0">
                <p class="who">{{ p[0] }}</p>
                <h3>{{ p[1] }}</h3>
                <ul>
                  @for (x of p[2]; track x) { <li>{{ x }}</li> }
                </ul>
              </div>
            }
          </div>
        </div>
      </section>

      <section>
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().why.eyebrow }}</p>
            <h2>{{ c().why.h2 }}</h2>
          </div>
          <div class="why">
            @for (w of c().why.items; track w[0]) {
              <div><h4>{{ w[0] }}</h4><p class="muted">{{ w[1] }}</p></div>
            }
          </div>
        </div>
      </section>

      <section>
        <div class="wrap">
          <div class="sec-head">
            <p class="eyebrow">{{ c().faq.eyebrow }}</p>
            <h2>{{ c().faq.h2 }}</h2>
          </div>
          <div class="faq">
            @for (f of c().faq.items; track f[0]; let i = $index) {
              <details [open]="i === 0"><summary>{{ f[0] }}</summary><p class="muted" [innerHTML]="f[1]"></p></details>
            }
          </div>
        </div>
      </section>

      <section class="close">
        <div class="wrap row">
          <div>
            <h2>{{ c().close.h2 }}</h2>
            <p>{{ c().close.p }}</p>
          </div>
          <div class="close-ctas">
            <a class="btn lg invert" routerLink="/register">{{ c().close.cta }}</a>
            <a class="close-demo" [href]="waLink()" target="_blank" rel="noopener">{{ c().close.demo }}</a>
          </div>
        </div>
      </section>

      <footer>
        <div class="wrap row"><span>{{ c().footer[0] }}</span><a routerLink="/login">{{ c().footer[1] }}</a></div>
      </footer>
    </main>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; }
    .wrap { width: min(1140px, calc(100% - 3rem)); margin-inline: auto; }
    @media (max-width: 640px) { .wrap { width: calc(100% - 2rem); } }
    .spacer { flex: 1; }
    h1, h2, h3, h4 { margin: 0; line-height: 1.22; }
    :host-context(html[lang='ar']) h1, :host-context(html[lang='ar']) h2 { line-height: 1.35; }
    p { margin: 0; }
    ul { margin: 0; padding: 0; list-style: none; }
    .eyebrow { font-size: 0.78rem; font-weight: 700; letter-spacing: 0.1em; text-transform: uppercase; color: var(--brand); }
    :host-context(html[lang='ar']) .eyebrow { letter-spacing: 0; font-size: 0.86rem; }

    .topbar { position: sticky; top: 0; z-index: 20; background: var(--bg); background: color-mix(in srgb, var(--bg) 88%, transparent); backdrop-filter: blur(10px); border-bottom: 1px solid var(--line); }
    .topbar .wrap { display: flex; align-items: center; gap: 0.6rem; padding: 0.65rem 0; }
    .logo { display: inline-flex; color: var(--ink); }
    .chip { font: inherit; font-size: 0.85rem; font-weight: 600; background: var(--raised); color: var(--ink-soft); border: 1px solid var(--line); border-radius: 999px; padding: 0.38rem 0.85rem; cursor: pointer; }
    .chip:hover { border-color: var(--line-strong); color: var(--ink); }
    .btn.sm { padding: 0.42rem 0.95rem; font-size: 0.88rem; border-radius: 999px; }
    .btn.lg { padding: 0.75rem 1.5rem; font-size: 1rem; border-radius: 999px; }
    @media (max-width: 560px) { .topbar .btn-outline { display: none; } }

    .hero { padding: 3.4rem 0 3rem; }
    .two { display: grid; grid-template-columns: 1.05fr 0.95fr; gap: 3rem; align-items: center; }
    @media (max-width: 940px) { .two { grid-template-columns: 1fr; gap: 2.4rem; } }
    .hero h1 { font-size: clamp(2.1rem, 5vw, 3.3rem); font-weight: 800; margin: 0.6rem 0 0.9rem; }
    .hero .sub { font-size: 1.1rem; color: var(--ink-soft); max-width: 58ch; }
    .cta { display: flex; flex-wrap: wrap; gap: 0.7rem; margin-top: 1.6rem; }
    .note { margin-top: 1rem; font-size: 0.86rem; }
    .wa { border-color: var(--ok); color: var(--ok); }
    .wa:hover { background: var(--ok-bg); }
    .wa-dot { width: 9px; height: 9px; border-radius: 50%; background: var(--ok); display: inline-block; }
    .textlink { margin-top: 0.9rem; background: none; border: none; padding: 0; font: inherit; font-weight: 600; color: var(--brand); cursor: pointer; }
    .close-ctas { display: flex; flex-direction: column; align-items: center; gap: 0.5rem; }
    .close-demo { color: var(--on-brand); font-size: 0.9rem; text-decoration: underline; text-underline-offset: 3px; opacity: 0.9; }


    section { padding: 3.4rem 0; }
    .band { background: var(--raised); border-block: 1px solid var(--line); }
    .sec-head { max-width: 62ch; margin-bottom: 1.8rem; }
    .sec-head h2 { font-size: clamp(1.6rem, 3.2vw, 2.15rem); margin: 0.5rem 0 0.6rem; }

    .steps { display: grid; grid-template-columns: repeat(5, 1fr); }
    @media (max-width: 900px) { .steps { grid-template-columns: 1fr 1fr; } }
    @media (max-width: 520px) { .steps { grid-template-columns: 1fr; } }
    .step { padding: 1.1rem 1.2rem; border-inline-start: 2px solid var(--line-strong); }
    .step:first-child { border-inline-start-color: var(--brand); }
    .step .t { font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace; font-size: 0.8rem; color: var(--brand); font-weight: 700; }
    .step h4 { font-size: 1rem; margin: 0.25rem 0 0.35rem; }
    .step p { font-size: 0.88rem; color: var(--ink-soft); }

    .pa { border: 1px solid var(--line); border-radius: var(--radius); overflow: hidden; background: var(--card); }
    .pa-row { display: grid; grid-template-columns: 1fr 1.25fr; border-top: 1px solid var(--line); }
    .pa-row:first-child { border-top: 0; }
    .pa-row > div { padding: 0.95rem 1.15rem; font-size: 0.94rem; }
    .pa-pain { color: var(--ink-soft); background: var(--raised); }
    .pa-fix ::ng-deep b { color: var(--brand); font-weight: 600; }
    @media (max-width: 700px) { .pa-row { grid-template-columns: 1fr; } .pa-pain { border-bottom: 1px dashed var(--line); } }

    .cat { display: grid; grid-template-columns: repeat(3, 1fr); gap: 0 2.2rem; }
    @media (max-width: 980px) { .cat { grid-template-columns: 1fr 1fr; } }
    @media (max-width: 640px) { .cat { grid-template-columns: 1fr; } }
    .feat { padding: 1.4rem 0; border-top: 1px solid var(--line); }
    .feat h3 { font-size: 1.04rem; margin: 0 0 0.55rem; }
    .feat li { font-size: 0.88rem; color: var(--ink-soft); padding-inline-start: 1.05rem; position: relative; margin-bottom: 0.3rem; }
    .feat li::before { content: ''; position: absolute; inset-inline-start: 0; top: 0.62em; width: 5px; height: 5px; border-radius: 50%; background: var(--brand); opacity: 0.55; }
    .feat li ::ng-deep b { color: var(--ink); font-weight: 600; }

    .portals { display: grid; grid-template-columns: repeat(3, 1fr); gap: 1rem; }
    @media (max-width: 860px) { .portals { grid-template-columns: 1fr; } }
    .portal.lead { border-color: var(--brand); }
    .who { font-size: 0.76rem; letter-spacing: 0.1em; text-transform: uppercase; color: var(--ink-faint); }
    :host-context(html[lang='ar']) .who { letter-spacing: 0; }
    .portal h3 { font-size: 1.15rem; margin: 0.3rem 0 0.7rem; }
    .portal li { font-size: 0.88rem; color: var(--ink-soft); margin-bottom: 0.34rem; padding-inline-start: 1.1rem; position: relative; }
    .portal li::before { content: '→'; position: absolute; inset-inline-start: 0; color: var(--brand); font-size: 0.8rem; }
    :host-context(html[dir='rtl']) .portal li::before { content: '←'; }

    .why { display: grid; grid-template-columns: repeat(3, 1fr); gap: 1.1rem 2rem; }
    @media (max-width: 900px) { .why { grid-template-columns: 1fr 1fr; } }
    @media (max-width: 600px) { .why { grid-template-columns: 1fr; } }
    .why h4 { font-size: 0.98rem; margin-bottom: 0.3rem; }
    .why p { font-size: 0.88rem; }

    .faq { display: grid; gap: 0.5rem; max-width: 82ch; }
    details { background: var(--card); border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.85rem 1.1rem; }
    details[open] { border-color: var(--line-strong); }
    summary { cursor: pointer; font-weight: 600; font-size: 0.96rem; list-style: none; display: flex; gap: 0.6rem; align-items: baseline; }
    summary::-webkit-details-marker { display: none; }
    summary::before { content: '+'; color: var(--brand); font-weight: 700; }
    details[open] summary::before { content: '−'; }
    details p { margin-top: 0.6rem; font-size: 0.9rem; }
    details p ::ng-deep b { font-weight: 700; color: var(--ink); }

    .close { background: linear-gradient(150deg, var(--brand), var(--brand-strong)); color: var(--on-brand); }
    .row { display: flex; flex-wrap: wrap; gap: 1.5rem; align-items: center; justify-content: space-between; }
    .close .wrap { padding: 0.4rem 0; }
    .close h2 { font-size: clamp(1.5rem, 3vw, 2.1rem); color: var(--on-brand); }
    .close p { color: color-mix(in srgb, var(--on-brand) 82%, transparent); margin-top: 0.4rem; }
    .btn.invert { background: var(--on-brand); color: var(--brand-strong); box-shadow: none; }
    footer { padding: 1.5rem 0 2.4rem; color: var(--ink-faint); font-size: 0.84rem; }

  `,
})
export class LandingPage {
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  protected readonly c = computed(() => LANDING[this.i18n.lang()]);
  /** wa.me deep link with a prefilled greeting in the visitor's language. */
  protected readonly waLink = computed(() =>
    `https://wa.me/${DEMO_WHATSAPP.number}?text=${encodeURIComponent(DEMO_WHATSAPP.message[this.i18n.lang()])}`);

  scrollTo(id: string): void {
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
}
