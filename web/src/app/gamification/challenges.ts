import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { environment } from '../../environments/environment';
import { GroupsApi } from '../core/api.services';
import { AuthService } from '../core/auth.service';
import { I18n } from '../core/i18n';
import { Group } from '../core/models';

interface Challenge {
  id: string;
  title: string;
  groupName: string;
  reward: string;
  target: number;
  closedAtUtc: string | null;
  scores: { studentId: string; name: string; nameAr: string | null; points: number }[];
}

@Component({
  selector: 'app-challenges',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './challenges.scss',
  template: `
    @if (staff) {
      <h1>{{ ar() ? 'مركز التحديات' : 'Challenge center' }}</h1>
      <form class="card" #editor="ngForm" (ngSubmit)="publish()">
        <div class="intro">
          <h2>{{ ar() ? 'تحدي جديد' : 'New challenge' }}</h2>
          {{
            ar()
              ? 'يحصل كل طالب يصل للهدف على اللقب. تُحسب نقاط كل الأنشطة من وقت النشر حتى إغلاق التحدي.'
              : 'Everyone who reaches the goal earns the title. All XP earned from publication until you close the challenge counts.'
          }}
        </div>
        <label
          >{{ ar() ? 'المجموعة' : 'Group' }}
          <select name="group" [(ngModel)]="groupId" required>
            <option value="" disabled>{{ ar() ? 'اختر مجموعة' : 'Select a group' }}</option>
            @for (g of groups(); track g.id) {
              <option [value]="g.id">{{ g.name }} · {{ g.courseTitle }}</option>
            }
          </select>
        </label>
        <label
          >{{ ar() ? 'اسم التحدي' : 'Challenge name'
          }}<input
            name="title"
            required
            maxlength="100"
            [(ngModel)]="title"
            [placeholder]="ar() ? 'رحلة إلى المريخ' : 'Mission to Mars'"
        /></label>
        <label
          >{{ ar() ? 'النقاط المطلوبة' : 'XP goal'
          }}<input name="target" type="number" required min="1" max="100000" [(ngModel)]="target"
        /></label>
        <label
          >{{ ar() ? 'لقب المكافأة' : 'Reward title'
          }}<input
            name="reward"
            required
            maxlength="80"
            [(ngModel)]="reward"
            [placeholder]="ar() ? 'رائد الفضاء' : 'Star pilot'"
        /></label>
        <button class="btn" [disabled]="busy() || editor.invalid || !valid()">
          {{ ar() ? 'نشر التحدي' : 'Publish challenge' }}
        </button>
      </form>
    }
    @if (error() || groupError()) {
      <p class="alert alert-danger" role="alert">
        {{ ar() ? 'تعذر إتمام الطلب.' : 'Request failed.' }}
        <button class="btn" (click)="reload()">{{ ar() ? 'تحديث' : 'Reload' }}</button>
      </p>
    }
    @if (boards().length || staff) {
      <div class="head">
        <h2>{{ ar() ? 'تحديات المجموعة' : 'Group challenges' }}</h2>
        <button class="btn btn-outline" [disabled]="busy()" (click)="load()">
          {{ ar() ? 'تحديث' : 'Refresh' }}
        </button>
      </div>
      @if (!busy() && !boards().length && !error()) {
        <p>{{ ar() ? 'لم يتم نشر تحديات بعد.' : 'No challenges published yet.' }}</p>
      }
    }
    @for (c of boards(); track c.id) {
      <article class="card">
        <div class="muted">
          {{ c.groupName }} ·
          {{ c.closedAtUtc ? (ar() ? 'مغلق' : 'Closed') : ar() ? 'نشط' : 'Active' }} ·
          <bdi dir="ltr">{{ c.target }} XP</bdi>
        </div>
        <h3>{{ c.title }}</h3>
        <div class="prize">✦ {{ ar() ? 'اللقب' : 'Reward' }} · {{ c.reward }}</div>
        @for (s of c.scores; track s.studentId) {
          <div class="score">
            @if (staff) {
              <bdi>{{ i18n.name(s.name, s.nameAr) }}</bdi>
            }
            <bdi dir="ltr">{{ s.points }} XP</bdi>
            @if (s.points >= c.target) {
              <strong>{{ ar() ? '✦ تم الفوز باللقب' : '✦ Title earned' }}</strong>
            }
          </div>
          <progress [attr.aria-label]="c.title" [value]="s.points" [max]="c.target"></progress>
        } @empty {
          <p>{{ ar() ? 'لا يوجد طلاب نشطون' : 'No active students' }}</p>
        }
        @if (staff && !c.closedAtUtc) {
          @if (confirming() === c.id) {
            <p>{{ ar() ? 'إيقاف احتساب النقاط نهائيًا؟' : 'Stop counting XP permanently?' }}</p>
            <button class="btn" [disabled]="busy()" (click)="save('/' + c.id + '/close', {})">
              {{ ar() ? 'تأكيد الإغلاق' : 'Confirm close' }}
            </button>
            <button class="btn btn-outline" (click)="confirming.set(null)">
              {{ ar() ? 'إلغاء' : 'Cancel' }}
            </button>
          } @else {
            <button class="btn btn-outline" (click)="confirming.set(c.id)">
              {{ ar() ? 'إغلاق التحدي' : 'Close challenge' }}
            </button>
          }
        }
      </article>
    }
  `,
})
export class Challenges {
  protected readonly i18n = inject(I18n);
  protected readonly ar = computed(() => this.i18n.lang() === 'ar');
  protected readonly staff = inject(AuthService).hasRole('Teacher', 'CenterAdmin', 'PlatformAdmin');
  private readonly http = inject(HttpClient);
  private readonly api = inject(GroupsApi);
  private readonly url = environment.apiUrl + '/arena/challenges';
  protected readonly boards = signal<Challenge[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal(false);
  protected readonly groupError = signal(false);
  protected readonly confirming = signal<string | null>(null);
  protected title = '';
  protected reward = '';
  protected groupId = '';
  protected target = 100;
  constructor() {
    this.reload();
  }
  protected reload() {
    if (this.staff)
      this.api.list(1, 500).subscribe({
        next: (r) => {
          this.groups.set(r.items.filter((g) => g.isActive));
          this.groupError.set(false);
        },
        error: () => this.groupError.set(true),
      });
    this.load();
  }
  protected valid() {
    return (
      this.groupId &&
      this.title.trim() &&
      this.reward.trim() &&
      Number.isInteger(this.target) &&
      this.target >= 1 &&
      this.target <= 100000
    );
  }
  protected publish() {
    if (!this.valid()) return;
    this.save('', {
      groupId: this.groupId,
      title: this.title.trim(),
      reward: this.reward.trim(),
      target: this.target,
    });
  }
  protected load() {
    if (this.busy()) return;
    this.busy.set(true);
    this.http
      .get<Challenge[]>(this.url)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (items) => {
          this.boards.set(items);
          this.error.set(false);
        },
        error: () => this.error.set(true),
      });
  }
  protected save(path: string, body: object) {
    if (this.busy()) return;
    this.busy.set(true);
    this.http.post(this.url + path, body).subscribe({
      next: () => {
        if (!path) {
          this.title = '';
          this.reward = '';
        }
        this.confirming.set(null);
        this.busy.set(false);
        this.load();
      },
      error: () => {
        this.busy.set(false);
        this.error.set(true);
      },
    });
  }
}
