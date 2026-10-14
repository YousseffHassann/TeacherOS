import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ChatApi, ParentsApi, StudentsApi } from '../../core/api.services';
import { ChatHub } from '../../core/chat-hub';
import { ChatUnread } from '../../core/chat-unread';
import { ChatThread } from '../../core/chat-thread';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Conversation, ConversationListItem, Parent, StudentListItem } from '../../core/models';

/** The center's shared inbox: every teacher/admin sees the same threads. */
@Component({
  selector: 'app-messages-page',
  imports: [DatePipe, FormsModule, TPipe, ChatThread, GradeLevelPipe],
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
          <button class="conv" [class.selected]="selected()?.id === item.id" (click)="select(item)">
            <div class="conv-top">
              <span class="conv-name">{{ i18n.name(item.participantName, item.participantNameAr) }}</span>
              <span class="conv-time muted">{{ item.lastMessageAtUtc | date: 'short' }}</span>
            </div>
            <div class="conv-bottom">
              <span class="badge" [class.badge-ok]="item.participantType === 'Student'" [class.badge-warn]="item.participantType === 'Parent'">
                {{ (item.participantType === 'Student' ? 'chat.student' : 'chat.parent') | t }}
              </span>
              <span class="preview muted">{{ item.lastMessagePreview }}</span>
              @if (item.unreadCount > 0) {
                <span class="dot">{{ item.unreadCount > 9 ? '9+' : item.unreadCount }}</span>
              }
            </div>
          </button>
        } @empty {
          <p class="muted empty">{{ (listLoaded() ? 'chat.empty' : 'common.loading') | t }}</p>
        }
      </div>

      <div class="card thread-pane">
        @if (selected(); as conversation) {
          <div class="thread-head">
            <button class="btn btn-outline btn-small back" (click)="selected.set(null)" [attr.aria-label]="'common.back' | t">‹</button>
            <strong>{{ i18n.name(conversation.participantName, conversation.participantNameAr) }}</strong>
            <span class="badge" [class.badge-ok]="conversation.participantType === 'Student'" [class.badge-warn]="conversation.participantType === 'Parent'">
              {{ (conversation.participantType === 'Student' ? 'chat.student' : 'chat.parent') | t }}
            </span>
          </div>
          <app-chat-thread [conversationId]="conversation.id" />
        } @else {
          <p class="muted select-prompt">{{ 'chat.selectPrompt' | t }}</p>
        }
      </div>
    </div>
  `,
  styles: `
    .picker { margin-bottom: 1rem; padding: 0.8rem; }
    .picker-tabs { display: flex; gap: 0.5rem; margin-bottom: 0.6rem; flex-wrap: wrap; }
    .picker-search { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; background: var(--card); color: var(--ink); }
    .picker-row {
      display: block; width: 100%; text-align: start; background: none; border: 0;
      padding: 0.5rem 0.6rem; border-radius: 8px; cursor: pointer; color: var(--ink); font-size: 0.92rem;
    }
    .picker-row:hover { background: var(--bg); }
    .split { display: grid; grid-template-columns: minmax(230px, 1fr) 2fr; gap: 1rem; align-items: stretch; }
    .list-pane { padding: 0.5rem; overflow-y: auto; max-height: 70dvh; }
    .thread-pane { display: flex; flex-direction: column; min-height: 60dvh; max-height: 70dvh; padding: 0.8rem 1rem; }
    .conv {
      display: block; width: 100%; text-align: start; background: none; border: 0;
      border-bottom: 1px solid var(--line); padding: 0.6rem 0.5rem; cursor: pointer; color: var(--ink);
    }
    .conv:last-of-type { border-bottom: 0; }
    .conv:hover { background: var(--bg); }
    .conv.selected { background: var(--brand-soft); border-radius: 8px; }
    .conv-top { display: flex; justify-content: space-between; gap: 0.5rem; }
    .conv-name { font-weight: 650; font-size: 0.93rem; }
    .conv-time { font-size: 0.72rem; }
    .conv-bottom { display: flex; align-items: center; gap: 0.4rem; margin-top: 0.2rem; }
    .preview { flex: 1; font-size: 0.82rem; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .dot {
      background: var(--danger); color: var(--card); border-radius: 999px;
      font-size: 0.68rem; font-weight: 700; padding: 0.05rem 0.4rem;
    }
    .thread-head { display: flex; align-items: center; gap: 0.6rem; padding-bottom: 0.6rem; border-bottom: 1px solid var(--line); }
    .back { display: none; }
    .select-prompt { margin: auto; text-align: center; }
    .empty { padding: 0.8rem; }
    @media (max-width: 900px) {
      .split { grid-template-columns: 1fr; }
      .split.thread-open .list-pane { display: none; }
      .split:not(.thread-open) .thread-pane { display: none; }
      .back { display: inline-block; }
    }
  `,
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
