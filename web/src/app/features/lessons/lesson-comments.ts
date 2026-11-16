import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  signal,
  ChangeDetectionStrategy
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { LessonCommentsApi } from '../../core/api.services';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import {
  ApiProblem,
  LessonComment,
  LessonCommentReactionSummary,
  LessonCommentReactor,
  LessonCommentThread,
} from '../../core/models';

const REACTIONS = ['👍', '❤️', '😂', '😮', '😢', '🎉'];

/**
 * Discussion thread under a lesson. Shared across the staff lesson page and the student
 * portal — the API decides per caller what may be posted or deleted, the component only
 * renders what it gets back (canDelete flags, author badges, the thread lock and who may
 * lift it).
 */
@Component({
  selector: 'app-lesson-comments',
  imports: [DatePipe, NgTemplateOutlet, FormsModule, TPipe],
  template: `
    <div class="card comments-card">
      <div class="thread-head">
        <h3>
          {{ 'comments.title' | t }} <span class="muted count">({{ comments().length }})</span>
          @if (closed()) {
            <span class="badge badge-off">🔒 {{ 'comments.closed' | t }}</span>
          }
        </h3>
        @if (canClose()) {
          <button class="btn btn-outline btn-small no-print" type="button" [disabled]="toggling()" (click)="toggleClosed()">
            {{ (closed() ? 'comments.reopen' : 'comments.close') | t }}
          </button>
        }
      </div>

      @if (closed()) {
        <p class="closed-notice muted">
          {{ (canClose() ? 'comments.closedStaffHint' : 'comments.closedNotice') | t }}
        </p>
      }

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      @for (comment of topLevel(); track comment.id) {
        <div class="comment">
          <ng-container *ngTemplateOutlet="commentBody; context: { $implicit: comment }" />
          @for (reply of repliesOf(comment.id); track reply.id) {
            <div class="reply">
              <ng-container *ngTemplateOutlet="commentBody; context: { $implicit: reply }" />
            </div>
          }
        </div>
      } @empty {
        <p class="muted">{{ (loaded() ? 'comments.empty' : 'common.loading') | t }}</p>
      }

      <ng-template #commentBody let-comment>
        <div class="head">
          <span class="author">{{ i18n.name(comment.authorName, comment.authorNameAr) }}</span>
          @if (comment.authorIsStaff) {
            <span class="badge badge-ok">{{ 'comments.teacher' | t }}</span>
          }
          <span class="muted time">{{ comment.createdAtUtc | date: 'short' }}</span>
        </div>
        <div class="body" dir="auto">{{ comment.body }}</div>
        <div class="actions">
          @for (reaction of comment.reactions; track reaction.emoji) {
            <button class="chip" [class.active]="reaction.reactedByMe" [title]="namesOf(reaction)"
                    (click)="toggleReaction(comment, reaction.emoji, reaction.reactedByMe)">
              {{ reaction.emoji }} {{ reaction.count }}
            </button>
          }
          <div class="palette-wrap">
            <button class="chip add" (click)="paletteFor.set(paletteFor() === comment.id ? null : comment.id)"
                    [attr.aria-label]="'comments.react' | t">🙂+</button>
            @if (paletteFor() === comment.id) {
              <div class="palette card">
                @for (emoji of palette; track emoji) {
                  <button class="chip" (click)="react(comment, emoji)">{{ emoji }}</button>
                }
              </div>
            }
          </div>
          @if (comment.reactions.length) {
            <button class="link" [attr.aria-expanded]="reactorsFor() === comment.id"
                    (click)="reactorsFor.set(reactorsFor() === comment.id ? null : comment.id)">
              {{ 'comments.whoReacted' | t }}
            </button>
          }
          @if (!comment.parentCommentId && canPost()) {
            <button class="link" (click)="replyTo.set(comment)">{{ 'comments.reply' | t }}</button>
          }
          @if (comment.canDelete) {
            <button class="link danger" (click)="remove(comment)">{{ 'common.delete' | t }}</button>
          }
        </div>
        @if (reactorsFor() === comment.id && comment.reactions.length) {
          <ul class="reactors">
            @for (reactor of reactorsOf(comment); track reactor.userId) {
              <li><span class="reactor-emoji">{{ reactor.emoji }}</span> {{ reactor.name }}</li>
            }
          </ul>
        }
      </ng-template>

      @if (canPost()) {
        <form class="composer no-print" (ngSubmit)="post()">
          @if (replyTo(); as target) {
            <div class="replying muted">
              {{ 'comments.replyingTo' | t }} {{ i18n.name(target.authorName, target.authorNameAr) }}
              <button class="link" type="button" (click)="replyTo.set(null)">{{ 'common.cancel' | t }}</button>
            </div>
          }
          <div class="composer-row">
            <textarea [placeholder]="'comments.placeholder' | t" [(ngModel)]="draft" name="commentDraft" rows="2" dir="auto"></textarea>
            <button class="btn btn-primary" type="submit" [disabled]="posting() || !draft.trim()">
              {{ 'comments.post' | t }}
            </button>
          </div>
        </form>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* A tapped comment alert scrolls here; clear the sticky mobile bar. */
    :host { display: block; scroll-margin-top: 4rem; }
    .comments-card { margin-bottom: 1rem; }
    .thread-head { display: flex; justify-content: space-between; align-items: center; gap: 0.5rem; flex-wrap: wrap; margin-bottom: 0.5rem; }
    .thread-head h3 { display: flex; align-items: center; gap: 0.45rem; flex-wrap: wrap; margin: 0; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .closed-notice { font-size: 0.85rem; margin: 0.4rem 0 0.2rem; }
    .count { font-weight: 500; font-size: 0.9rem; }
    .comment { padding: 0.7rem 0.2rem; border-bottom: 1px solid var(--line); }
    .comment:last-of-type { border-bottom: 0; }
    .reply { margin-inline-start: 1.6rem; margin-top: 0.6rem; padding-inline-start: 0.8rem; border-inline-start: 2px solid var(--line); }
    .head { display: flex; align-items: center; gap: 0.45rem; flex-wrap: wrap; }
    .author { font-weight: 650; font-size: 0.9rem; }
    .time { font-size: 0.75rem; }
    .body { white-space: pre-wrap; word-break: break-word; margin: 0.25rem 0 0.35rem; font-size: 0.93rem; }
    .actions { display: flex; align-items: center; gap: 0.35rem; flex-wrap: wrap; }
    .chip {
      background: var(--bg); border: 1px solid var(--line); border-radius: 999px;
      padding: 0.1rem 0.5rem; cursor: pointer; font-size: 0.82rem; color: var(--ink);
    }
    .chip.active { background: var(--brand-soft); border-color: var(--brand); }
    .chip.add { font-size: 0.78rem; }
    .palette-wrap { position: relative; }
    .palette {
      position: absolute; bottom: calc(100% + 6px); inset-inline-start: 0; z-index: 30;
      display: flex; flex-wrap: wrap; gap: 0.25rem; padding: 0.35rem;
      max-width: min(70vw, 16rem); box-shadow: 0 6px 20px rgba(0,0,0,0.15);
    }
    .link { background: none; border: 0; color: var(--brand); cursor: pointer; font-size: 0.8rem; font-weight: 600; }
    .link.danger { color: var(--danger); }
    .reactors {
      list-style: none; margin: 0.4rem 0 0; padding: 0.4rem 0.6rem; display: grid; gap: 0.2rem;
      background: var(--bg); border: 1px solid var(--line); border-radius: 10px; font-size: 0.82rem;
    }
    .reactor-emoji { display: inline-block; min-width: 1.4rem; }
    .composer { margin-top: 0.8rem; }
    .replying { display: flex; gap: 0.5rem; align-items: center; font-size: 0.8rem; margin-bottom: 0.3rem; }
    .composer-row { display: flex; gap: 0.5rem; align-items: flex-end; }
    .composer-row textarea {
      flex: 1; resize: vertical; border: 1px solid var(--line); border-radius: 10px;
      padding: 0.55rem 0.75rem; font: inherit; background: var(--card); color: var(--ink);
    }
  `,
})
export class LessonComments {
  readonly lessonId = input.required<string>();

  private readonly api = inject(LessonCommentsApi);
  private readonly dialog = inject(DialogService);
  private readonly auth = inject(AuthService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  protected readonly i18n = inject(I18n);

  protected readonly palette = REACTIONS;
  protected readonly comments = signal<LessonComment[]>([]);
  protected readonly loaded = signal(false);
  /** Thread lock as reported by the API; staff (canClose) may still post while closed. */
  protected readonly closed = signal(false);
  protected readonly canClose = signal(false);
  protected readonly toggling = signal(false);
  protected readonly replyTo = signal<LessonComment | null>(null);
  protected readonly paletteFor = signal<string | null>(null);
  /** The comment whose "who reacted" list is open. */
  protected readonly reactorsFor = signal<string | null>(null);
  protected readonly posting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected draft = '';

  protected readonly topLevel = computed(() => this.comments().filter((c) => !c.parentCommentId));
  protected readonly canPost = computed(() => this.loaded() && (!this.closed() || this.canClose()));

  /** Set when the page was opened from a comment alert (`#comments`); cleared once scrolled. */
  private scrollPending = false;

  constructor() {
    effect(() => this.reload(this.lessonId()));
    // A tapped comment alert lands on the lesson with #comments: bring the discussion into
    // view once it has loaded — refetching first when the page was already open, since the
    // alert is about something newer than what is on screen.
    inject(ActivatedRoute)
      .fragment.pipe(takeUntilDestroyed())
      .subscribe((fragment) => {
        if (fragment !== 'comments') return;
        this.scrollPending = true;
        if (this.loaded()) this.reload(this.lessonId());
      });
  }

  protected repliesOf(commentId: string): LessonComment[] {
    return this.comments().filter((c) => c.parentCommentId === commentId);
  }

  /** Everyone who reacted to a comment, each with their emoji. */
  protected reactorsOf(comment: LessonComment): { userId: string; emoji: string; name: string }[] {
    return comment.reactions.flatMap((reaction) =>
      reaction.reactedBy.map((reactor) => ({
        userId: reactor.userId,
        emoji: reaction.emoji,
        name: this.nameOf(reactor),
      })),
    );
  }

  /** Hover text for a reaction chip: who picked that emoji. */
  protected namesOf(reaction: LessonCommentReactionSummary): string {
    return reaction.reactedBy.map((reactor) => this.nameOf(reactor)).join(this.i18n.isRtl() ? '، ' : ', ');
  }

  private nameOf(reactor: LessonCommentReactor): string {
    return reactor.userId === this.auth.user()?.id
      ? this.i18n.t('comments.you')
      : this.i18n.name(reactor.name, reactor.nameAr);
  }

  protected post(): void {
    const body = this.draft.trim();
    if (!body || this.posting()) return;
    this.posting.set(true);
    this.error.set(null);
    this.api.add(this.lessonId(), body, this.replyTo()?.id ?? null).subscribe({
      next: () => {
        this.draft = '';
        this.replyTo.set(null);
        this.posting.set(false);
        this.reload(this.lessonId());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        this.posting.set(false);
      },
    });
  }

  /** Staff: locks or reopens the thread. The API answers with the whole thread, so no reload. */
  protected toggleClosed(): void {
    if (this.toggling()) return;
    this.toggling.set(true);
    this.error.set(null);
    this.api.setClosed(this.lessonId(), !this.closed()).subscribe({
      next: (thread) => {
        this.applyThread(thread);
        this.toggling.set(false);
      },
      error: (response: HttpErrorResponse) => {
        this.showError(response);
        this.toggling.set(false);
      },
    });
  }

  protected toggleReaction(comment: LessonComment, emoji: string, mine: boolean): void {
    const request = mine
      ? this.api.unreact(this.lessonId(), comment.id)
      : this.api.react(this.lessonId(), comment.id, emoji);
    request.subscribe({
      next: (updated) => this.replace(updated),
      error: (response: HttpErrorResponse) => this.showError(response),
    });
  }

  protected react(comment: LessonComment, emoji: string): void {
    this.paletteFor.set(null);
    this.api.react(this.lessonId(), comment.id, emoji).subscribe({
      next: (updated) => this.replace(updated),
      error: (response: HttpErrorResponse) => this.showError(response),
    });
  }

  protected async remove(comment: LessonComment): Promise<void> {
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('comments.deleteConfirmTitle'),
      message: this.i18n.t('comments.deleteConfirm'),
      danger: true,
    });
    if (!confirmed) return;
    this.api.delete(this.lessonId(), comment.id).subscribe({
      next: () => this.reload(this.lessonId()),
      error: (response: HttpErrorResponse) => this.showError(response),
    });
  }

  private replace(updated: LessonComment): void {
    this.comments.update((list) => list.map((c) => (c.id === updated.id ? updated : c)));
  }

  private showError(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? this.i18n.t('common.error'));
  }

  private applyThread(thread: LessonCommentThread): void {
    this.closed.set(thread.isClosed);
    this.canClose.set(thread.canClose);
    this.comments.set(thread.comments);
    // A pending reply target is stale once a student loses the right to post.
    if (thread.isClosed && !thread.canClose) this.replyTo.set(null);
  }

  private reload(lessonId: string): void {
    this.api.list(lessonId).subscribe({
      next: (thread) => {
        this.loaded.set(true);
        this.applyThread(thread);
        if (this.scrollPending) {
          this.scrollPending = false;
          afterNextRender(
            () => this.host.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' }),
            { injector: this.injector },
          );
        }
      },
      error: (response: HttpErrorResponse) => {
        this.loaded.set(true);
        this.showError(response);
      },
    });
  }
}
