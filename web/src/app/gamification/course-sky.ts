import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { I18n, TPipe } from '../core/i18n';
import { CourseEnrollment } from '../core/models';
import { courseSky } from './sky';

/**
 * The teacher's side of the students' star map: a welcome over a night sky where every planet is
 * one of their courses, sized by how many students are in it. Exact figures for every course
 * stay in the enrollment chart further down the dashboard.
 */
@Component({
  selector: 'app-course-sky',
  imports: [RouterLink, TPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './course-sky.scss',
  template: `
    <section>
      <div class="intro">
        <h1>{{ 'sportal.welcome' | t }}, {{ name() }}</h1>
        <p>{{ 'dash.intro' | t }}</p>
        <a class="add" routerLink="/students/new">{{ 'dash.addStudent' | t }}</a>
      </div>
      @if (planets(); as list) {
        @if (list.length > 0) {
          <div class="sky">
            <ul [attr.aria-label]="'dash.studentsPerCourse' | t">
              @for (p of list; track p.id) {
                <li [style.--planet]="p.color" [style.--size]="p.size + 'px'">
                  <span class="orbit" aria-hidden="true"><i [class.empty]="p.empty"></i></span>
                  <span class="title" [title]="p.title">{{ p.title }}</span>
                  <strong>{{ count(p.students) }}</strong>
                </li>
              }
            </ul>
            <p class="hint">{{ 'dash.skyHint' | t }}</p>
          </div>
        } @else {
          <div class="sky none">
            <p>{{ 'dash.skyEmpty' | t }}</p>
            <a routerLink="/courses/new">{{ 'dash.addCourse' | t }}</a>
          </div>
        }
      } @else {
        <div class="sky loading"></div>
      }
    </section>
  `,
})
export class CourseSky {
  private readonly i18n = inject(I18n);

  readonly name = input.required<string>();
  /** Null while the figures load: the welcome shows at once and the planets join it. */
  readonly courses = input.required<CourseEnrollment[] | null>();

  protected readonly planets = computed(() => {
    const courses = this.courses();
    return courses ? courseSky(courses) : null;
  });

  protected count(n: number): string {
    return new Intl.NumberFormat(this.i18n.lang() === 'ar' ? 'ar-EG' : 'en-EG').format(n);
  }
}
