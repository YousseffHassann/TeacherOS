import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ChatApi, ParentsApi, StudentsApi } from '../../core/api.services';
import { chatListStamp, hueOf, initialOf } from '../../core/chat-format';
import { ChatHub } from '../../core/chat-hub';
import { ChatUnread } from '../../core/chat-unread';
import { ChatThread } from '../../core/chat-thread';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Conversation, ConversationListItem, Parent, StudentListItem } from '../../core/models';

/** The center's shared inbox: every teacher/admin sees the same threads. */
@Component({
  selector: 'app-messages-page',
  imports: [FormsModule, TPipe, ChatThread, GradeLevelPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'chat.title' | t }}</h1>
      <button class="btn btn-primary" (click)="toggleNew()">{{ 'chat.new' | t }}</button>
    </div>

    @if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    }

    @if (newOpen()) {
      <div class="card picker">
        <div class="picker-tabs">
          <button class="btn btn-small" [class.btn-primary]="pickerType() === 'student'" [class.btn-outline]="pickerType() !== 'student'" (click)="setPickerType('student')">
            {{ 'chat.students' | t }}
          </button>
          <button class="btn btn-small" [class.btn-primary]="pickerType() === 'parent'" [class.btn-outline]="pickerType() !== 'parent'" (click)="setPickerType('parent')">
            {{ 'chat.parents' | t }}
          </button>
          <input
            class="picker-search"
            [placeholder]="(pickerType() === 'student' ? 'chat.searchStudents' : 'chat.searchParents') | t"
            [(ngModel)]="pickerSearch"
            (ngModelChange)="searchPicker()"
          />
        </div>
        @if (pickerType() === 'student') {
          @for (student of studentResults(); track student.id) {
            <button class="picker-row" (click)="startWithStudent(student)">
              {{ i18n.name(student.fullName, student.fullNameAr) }}
              @if (student.gradeLevel) { <span class="muted">· {{ student.gradeLevel | gradeLevel }}</span> }
            </button>
          } @empty {
            <p class="muted">{{ 'chat.noResults' | t }}</p>
          }
        } @else {
          @for (parent of parentResults(); track parent.id) {
            <button class="picker-row" (click)="startWithParent(parent)">
              {{ parent.firstName }} {{ parent.lastName }}
              @if (parent.phoneNumber) { <span class="muted">· {{ parent.phoneNumber }}</span> }
            </button>
          } @empty {
            <p class="muted">{{ 'chat.noResults' | t }}</p>
          }
        }
      </div>
    }

    <div class="split" [class.thread-open]="selected() !== null">
      <div class="card list-pane">
        @for (item of conversations(); track item.id) {
          <button
            class="conv"
            [class.selected]="selected()?.id === item.id"
            [class.unread]="item.unreadCount > 0"
            (click)="select(item)"
          >
            <span class="avatar" [style.--h]="hue(item.participantUserId)">{{ initial(item) }}</span>
            <span class="conv-main">
              <span class="line">
                <span class="name">{{ i18n.name(item.participantName, item.participantNameAr) }}</span>
                <span class="kind" [class.parent]="item.participantType === 'Parent'">
                  {{ (item.participantType === 'Student' ? 'chat.student' : 'chat.parent') | t }}
                </span>
                <span class="stamp">{{ stamp(item.lastMessageAtUtc) }}</span>
              </span>
              <span class="line">
                <span class="preview">{{ item.lastMessagePreview }}</span>
                @if (item.unreadCount > 0) {
                  <span class="dot">{{ item.unreadCount > 9 ? '9+' : item.unreadCount }}</span>
                }
              </span>
            </span>
          </button>
        } @empty {
          <p class="muted empty">{{ (listLoaded() ? 'chat.empty' : 'common.loading') | t }}</p>
        }
      </div>

      <div class="card thread-pane">
        @if (selected(); as conversation) {
          <div class="thread-head">
            <button class="back" (click)="selected.set(null)" [attr.aria-label]="'common.back' | t">‹</button>
            <span class="avatar" [style.--h]="hue(conversation.participantUserId)">{{ initial(conversation) }}</span>
            <span class="who">
              <strong>{{ i18n.name(conversation.participantName, conversation.participantNameAr) }}</strong>
              <small>{{ (conversation.participantType === 'Student' ? 'chat.student' : 'chat.parent') | t }}</small>
            </span>
          </div>
          <app-chat-thread [conversationId]="conversation.id" />
        } @else {
          <div class="select-prompt">
            <span aria-hidden="true">💬</span>
            <p>{{ 'chat.selectPrompt' | t }}</p>
          </div>
        }
      </div>
    </div>
  `,
  styles: `
    /* The inbox fills the page like a messenger; only the list and the thread scroll. */
    :host { display: flex; flex-direction: column; height: 100%; min-height: 30rem; }
    .picker { margin-bottom: 1rem; padding: 0.8rem; }
    .picker-tabs { display: flex; gap: 0.5rem; margin-bottom: 0.6rem; flex-wrap: wrap; }
    .picker-search { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; background: var(--card); color: var(--ink); }
    .picker-row {
      display: block; width: 100%; text-align: start; background: none; border: 0;
      padding: 0.5rem 0.6rem; border-radius: 8px; cursor: pointer; color: var(--ink); font-size: 0.92rem;
    }
    .picker-row:hover { background: var(--bg); }
    .split { flex: 1; min-height: 0; display: grid; grid-template-columns: minmax(min(100%, 260px), 1fr) 2.2fr; gap: 1rem; }
    .list-pane { min-height: 0; overflow-y: auto; padding: 0.4rem; }
    .thread-pane { min-height: 0; display: flex; flex-direction: column; padding: 0; overflow: hidden; }
    .conv {
      display: flex; align-items: center; gap: 0.7rem; width: 100%; padding: 0.6rem;
      background: none; border: 0; border-radius: 12px; cursor: pointer; color: var(--ink); text-align: start;
    }
    .conv:hover { background: var(--bg); }
    .conv.selected { background: var(--brand-soft); }
    .avatar {
      flex: none; width: 2.6rem; height: 2.6rem; border-radius: 50%; display: grid; place-items: center;
      font-weight: 700; background: hsl(var(--h) 65% 92%); color: hsl(var(--h) 50% 32%);
    }
    :host-context(html[data-theme='dark']) .avatar { background: hsl(var(--h) 30% 24%); color: hsl(var(--h) 70% 82%); }
    .conv-main { flex: 1; min-width: 0; display: grid; gap: 0.2rem; }
    .line { display: flex; align-items: center; gap: 0.4rem; }
    .name { font-weight: 650; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .kind { flex: none; font-size: 0.66rem; font-weight: 650; border-radius: 999px; padding: 0 0.45rem; background: var(--ok-bg); color: var(--ok); }
    .kind.parent { background: var(--warn-bg); color: var(--warn); }
    .stamp { margin-inline-start: auto; font-size: 0.72rem; color: var(--ink-faint); white-space: nowrap; }
    .preview { flex: 1; min-width: 0; font-size: 0.84rem; color: var(--ink-soft); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .conv.unread .stamp { color: var(--danger); font-weight: 700; }
    .conv.unread .preview { color: var(--ink); font-weight: 600; }
    .dot {
      flex: none; min-width: 1.3rem; text-align: center; border-radius: 999px; padding: 0.05rem 0.35rem;
      background: var(--danger); color: var(--on-danger); font-size: 0.68rem; font-weight: 700;
    }
    .thread-head { display: flex; align-items: center; gap: 0.7rem; padding: 0.65rem 1rem; border-bottom: 1px solid var(--line); }
    .thread-head .avatar { width: 2.4rem; height: 2.4rem; }
    .who { display: grid; line-height: 1.3; }
    .who small { font-size: 0.76rem; color: var(--ink-faint); }
    .back {
      display: none; width: 2.2rem; height: 2.2rem; border: 0; border-radius: 50%; background: none;
      color: var(--ink); font-size: 1.6rem; line-height: 1; cursor: pointer;
    }
    .back:hover { background: var(--bg); }
    .select-prompt { margin: auto; text-align: center; color: var(--ink-faint); }
    .select-prompt span { font-size: 2.6rem; }
    .empty { padding: 0.8rem; }
    @media (max-width: 900px) {
      :host { min-height: 0; }
      .split { grid-template-columns: 1fr; }
      .split.thread-open .list-pane, .split:not(.thread-open) .thread-pane { display: none; }
      .back { display: grid; place-items: center; }
      /* An open thread gets the whole screen, like a phone's messenger. */
      :host(.thread-open) .page-head, :host(.thread-open) .picker { display: none; }
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  host: { '[class.thread-open]': 'selected() !== null' },
})
export class MessagesPage {
  private readonly api = inject(ChatApi);
  private readonly studentsApi = inject(StudentsApi);
  private readonly parentsApi = inject(ParentsApi);
  private readonly hub = inject(ChatHub);
  private readonly chatUnread = inject(ChatUnread);
  protected readonly i18n = inject(I18n);

  protected readonly conversations = signal<ConversationListItem[]>([]);
  protected readonly listLoaded = signal(false);
  protected readonly selected = signal<Conversation | null>(null);
  protected readonly newOpen = signal(false);
  protected readonly pickerType = signal<'student' | 'parent'>('student');
  protected readonly studentResults = signal<StudentListItem[]>([]);
  protected readonly parentResults = signal<Parent[]>([]);
  protected readonly error = signal<string | null>(null);
  protected pickerSearch = '';
  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  /** `?conversation=` — set when a tapped chat notification lands here; opens that thread. */
  readonly conversation = input<string>();
  /** Opened once per link: going back to the list must not reopen it on the next refresh. */
  private openedFromLink: string | undefined;

  constructor() {
    this.chatUnread.init();
    this.refreshList();
    // Any push (even for the open thread) can reorder the inbox or bump previews.
    this.hub.messages.pipe(takeUntilDestroyed()).subscribe(() => this.refreshList());
    effect(() => {
      const id = this.conversation();
      if (!id || id === this.openedFromLink) return;
      const item = this.conversations().find((c) => c.id === id);
      if (!item) return; // runs again once the list arrives
      this.openedFromLink = id;
      untracked(() => this.select(item));
    });
  }

  protected stamp(iso: string): string {
    return chatListStamp(iso, this.i18n);
  }

  protected initial(c: Conversation | ConversationListItem): string {
    return initialOf(this.i18n.name(c.participantName, c.participantNameAr));
  }

  protected hue(key: string): number {
    return hueOf(key);
  }

  protected select(item: ConversationListItem): void {
    this.selected.set({
      id: item.id,
      participantType: item.participantType,
      participantUserId: item.participantUserId,
      studentId: item.studentId,
      parentId: item.parentId,
      participantName: item.participantName,
      participantNameAr: item.participantNameAr,
      unreadCount: item.unreadCount,
    });
    // The thread marks itself read; reflect that in the list shortly after.
    setTimeout(() => this.refreshList(), 600);
  }

  protected toggleNew(): void {
    this.newOpen.update((open) => !open);
    if (this.newOpen()) this.searchNow();
  }

  protected setPickerType(type: 'student' | 'parent'): void {
    this.pickerType.set(type);
    this.searchNow();
  }

  protected searchPicker(): void {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.searchNow(), 300);
  }

  protected startWithStudent(student: StudentListItem): void {
    this.start(student.id, null);
  }

  protected startWithParent(parent: Parent): void {
    this.start(null, parent.id);
  }

  private start(studentId: string | null, parentId: string | null): void {
    this.error.set(null);
    this.api.startConversation(studentId, parentId).subscribe({
      next: (conversation) => {
        this.newOpen.set(false);
        this.selected.set(conversation);
        this.refreshList();
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }

  private searchNow(): void {
    const term = this.pickerSearch.trim() || undefined;
    if (this.pickerType() === 'student') {
      this.studentsApi.list(1, 8, term).subscribe((r) => this.studentResults.set(r.items));
    } else {
      this.parentsApi.list(1, 8, term).subscribe((r) => this.parentResults.set(r.items));
    }
  }

  private refreshList(): void {
    this.api.conversations(1, 50).subscribe((r) => {
      this.listLoaded.set(true);
      // The open thread marks itself read — don't show its unread dot in the list.
      const openId = this.selected()?.id;
      this.conversations.set(
        r.items.map((item) => (item.id === openId ? { ...item, unreadCount: 0 } : item)),
      );
    });
  }
}
