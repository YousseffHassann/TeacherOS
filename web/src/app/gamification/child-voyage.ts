import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { StudentXp } from '../core/arena.models';
import { I18n } from '../core/i18n';
import { voyage } from './voyage';

/**
 * The top of a child's card in the parent portal: who it is, and how far they are on the same
 * star map they see themselves. Read-only: planets are unlocked by the child, not here.
 */
@Component({
  selector: 'app-child-voyage',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './child-voyage.scss',
  template: `
    <header>
      <div class="who">
        <h2>{{ name() }}</h2>
        @if (grade(); as g) {
          <p>{{ g }}</p>
        }
      </div>
      @if (map(); as m) {
        <div class="journey">
          <div class="planets" aria-hidden="true">
            @for (w of m.worlds; track $index) {
              <i [style.--planet]="w.color" [class.done]="w.done" [class.next]="!w.done && $index === m.focus">{{
                w.done ? '✓' : ''
              }}</i>
            }
          </div>
          <p>
            <strong>{{ discovered() }}</strong>
            @if (m.count < m.worlds.length) {
              <span>{{ next() }}</span>
            }
          </p>
        </div>
      } @else if (xp() === undefined) {
        <div class="journey loading"></div>
      }
    </header>
  `,
})
export class ChildVoyage {
  private readonly i18n = inject(I18n);

  readonly name = input.required<string>();
  readonly grade = input<string | null>(null);
  /** Undefined while loading; null when it could not be loaded, which leaves only the name. */
  readonly xp = input.required<StudentXp | null | undefined>();

  protected readonly map = computed(() => {
    const xp = this.xp();
    return xp ? voyage(xp, this.i18n.lang() === 'ar') : null;
  });

  protected readonly discovered = computed(() => {
    const m = this.map();
    return this.i18n
      .t('fportal.planets')
      .replace('{n}', String(m?.count ?? 0))
      .replace('{m}', String(m?.worlds.length ?? 0));
  });

  protected readonly next = computed(() => {
    const m = this.map();
    return this.i18n.t('fportal.nextPlanet').replace('{p}', m?.worlds[m.focus].name ?? '');
  });
}
