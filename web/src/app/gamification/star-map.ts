import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { StudentXp } from '../core/arena.models';
import { I18n } from '../core/i18n';
import { voyage } from './voyage';

@Component({
  selector: 'app-star-map',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './star-map.scss',
  template: ` @let m = map();
    @let w = m.worlds[selected() ?? m.focus];
    <section [style.--planet]="w.color">
      <div class="scene" aria-hidden="true">
        @for (planet of m.worlds; track $index) {
          @if (planet === w) {
            <svg viewBox="0 0 320 180">
              <path
                fill="#fff"
                d="M48 38l3 9 9 3-9 3-3 9-3-9-9-3 9-3zM265 107l2 6 6 2-6 2-2 6-2-6-6-2 6-2z"
              />
              <g transform="rotate(-20 160 90)">
                <ellipse
                  cx="160"
                  cy="90"
                  rx="123"
                  ry="24"
                  fill="none"
                  stroke="var(--planet)"
                  stroke-width="9"
                />
                <circle cx="160" cy="90" r="65" fill="var(--planet)" />
                <path
                  fill="#fff"
                  opacity=".36"
                  d="M104 58Q120 28 163 25Q140 36 194 41Q224 57 149 52Q106 52 104 58M98 75Q136 59 176 74T223 74Q189 100 144 81T98 75"
                />
                <path fill="#211655" opacity=".35" d="M191 33A65 65 0 1 1 96 100Q210 153 191 33" />
                <path d="M37 90a123 24 0 0 0 246 0" stroke="#fff" stroke-width="7" fill="none" />
                @if (w.done) {
                  <path fill="#fff" d="M160 48l8 20 22 2-17 14 5 21-18-12-18 12 5-21-17-14 22-2z" />
                }
              </g>
              <g class="ship">
                <path fill="#ffa858" d="M65 132l-30 25 38-12z" />
                <path fill="var(--planet)" d="M77 122l-24 5 4-10 31-6 2 33-12 7z" />
                <path fill="white" d="M60 131Q77 104 111 101Q103 130 72 143z" />
                <circle cx="87" cy="120" r="7" fill="#332b75" />
              </g>
            </svg>
          }
        }
      </div>
      <div class="info" aria-live="polite">
        <strong
          >{{ ar() ? 'خريطة النجوم' : 'Star map' }} ·
          <bdi dir="ltr">{{ m.count }} / {{ m.worlds.length }}</bdi></strong
        >
        <h2>{{ w.name }} {{ w.done ? '✦' : '' }}</h2>
        <div>
          {{ w.done ? (ar() ? 'تم الاكتشاف' : 'Discovered') : ar() ? 'للاكتشاف' : 'To discover' }} ·
          <bdi dir="ltr">{{ w.value }} / {{ w.goal }}</bdi> {{ w.unit }}
        </div>
        <div class="track"><div [style.width.%]="w.percent"></div></div>
      </div>
      @if (compact()) {
        <a routerLink="/portal/arena">{{ ar() ? 'استكشف الخريطة' : 'Explore map' }}</a>
      } @else {
        <div class="worlds">
          @for (p of m.worlds; track $index) {
            <button
              type="button"
              [style.--planet]="p.color"
              [attr.aria-pressed]="p === w"
              (click)="selected.set($index)"
            >
              <i aria-hidden="true">{{ p.done ? '✓' : '' }}</i
              >{{ p.name }}
            </button>
          }
        </div>
        <small>{{
          ar()
            ? 'اختر كوكبًا لعرض هدفه. يمكنك اكتشاف الكواكب بأي ترتيب.'
            : 'Select a planet to see its goal. Discover them in any order.'
        }}</small>
      }
    </section>`,
})
export class StarMap {
  readonly xp = input.required<StudentXp>();
  readonly compact = input(false);
  private readonly language = inject(I18n);
  protected readonly ar = computed(() => this.language.lang() === 'ar');
  protected readonly map = computed(() => voyage(this.xp(), this.ar()));
  protected readonly selected = signal<number | null>(null);
}
