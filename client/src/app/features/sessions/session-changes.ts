import { Component, OnInit, computed, inject, input, signal, viewChild } from '@angular/core';
import { SessionChange } from '../../core/api/models';
import { SessionChangesApi } from '../../core/api/session-changes.api';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { Clock, addDays } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { failureText } from '../../shared/errors';
import { formatDate, formatLongDate, formatTime } from '../../shared/format';
import { ScheduledGroup, changeWhen, isCancelled } from '../../shared/session-changes';
import { CancelSessionDialog } from './cancel-session';
import { MakeUpSessionDialog } from './make-up-session';
import { SessionMessagesDialog } from './session-messages';

/** How far back the card lists changes; everything ahead is listed. */
const daysListed = 30;

/** On the group's page: its cancelled and make-up sessions, and the buttons to add one. */
@Component({
  selector: 'app-session-changes',
  imports: [CancelSessionDialog, MakeUpSessionDialog, SessionMessagesDialog],
  template: `
    <section class="card" aria-labelledby="changes-title">
      <div class="page-header">
        <h2 id="changes-title">الحصص الملغية والتعويضية</h2>
        @if (canChange()) {
          <div class="actions">
            @if (group().schedules.length) {
              <button type="button" class="secondary" (click)="cancelDialog().show()">
                إلغاء حصة
              </button>
            }
            <button type="button" class="secondary" (click)="makeUpDialog().show()">
              حصة تعويضية
            </button>
          </div>
        }
      </div>
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }
      <ul class="change-list">
        @for (c of changes(); track c.id) {
          <li [attr.data-change]="c.id">
            <div>
              <p>
                <strong>{{ longDate(c.date) }}</strong>
                @if (c.kind === 1) {
                  <span class="pill warning">ملغية</span>
                } @else {
                  <span class="pill">تعويضية</span>
                }
              </p>
              @if (c.startTime && c.endTime) {
                <p>{{ formatTime(c.startTime) }} - {{ formatTime(c.endTime) }}</p>
              }
              @if (c.replacesDate) {
                <p class="muted">بدل حصة {{ formatDate(c.replacesDate) }}</p>
              }
              @if (c.reason) {
                <p class="muted">{{ c.kind === 1 ? 'السبب: ' : '' }}{{ c.reason }}</p>
              }
            </div>
            @if (canChange()) {
              <div class="row-actions">
                @if (open().includes(c)) {
                  <button type="button" class="secondary" (click)="makeUpDialog().show(c)">
                    إضافة تعويضية
                  </button>
                }
                <button type="button" class="secondary" (click)="messages().show(c)">
                  رسائل أولياء الأمور
                </button>
                <button
                  type="button"
                  class="secondary"
                  [attr.aria-label]="'تراجع عن ' + name(c)"
                  [disabled]="busy()"
                  (click)="undo(c)"
                >
                  تراجع
                </button>
              </div>
            }
          </li>
        } @empty {
          @if (loaded()) {
            <li class="muted">لا توجد حصص ملغية أو تعويضية في آخر 30 يومًا أو قادمة.</li>
          }
        }
      </ul>
    </section>

    @if (canChange()) {
      <app-cancel-session [group]="group()" (cancelled)="changed($event)" />
      <app-make-up-session [group]="group()" [replaceable]="open()" (added)="changed($event)" />
      <app-session-messages />
    }
  `,
})
export class SessionChangesComponent implements OnInit {
  readonly group = input.required<ScheduledGroup & { isActive: boolean }>();

  private readonly api = inject(SessionChangesApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(ConfirmService);
  private readonly today = inject(Clock).today();
  protected readonly cancelDialog = viewChild.required(CancelSessionDialog);
  protected readonly makeUpDialog = viewChild.required(MakeUpSessionDialog);
  protected readonly messages = viewChild.required(SessionMessagesDialog);

  protected readonly canChange = computed(
    () => this.group().isActive && this.auth.can(Permission.groups),
  );
  protected readonly changes = signal<SessionChange[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  /** Cancelled sessions nothing stands in for yet. */
  protected readonly open = computed(() => {
    const replaced = new Set(this.changes().map((c) => c.replacesDate));
    return this.changes().filter((c) => isCancelled(c) && !replaced.has(c.date));
  });

  protected readonly formatDate = formatDate;
  protected readonly formatTime = formatTime;
  protected readonly longDate = formatLongDate;

  ngOnInit(): void {
    this.load();
  }

  protected name(change: SessionChange): string {
    return isCancelled(change)
      ? `إلغاء حصة ${formatDate(change.date)}`
      : `الحصة التعويضية ${changeWhen(change)}`;
  }

  protected changed(change: SessionChange): void {
    this.error.set(null);
    this.done.set(
      isCancelled(change)
        ? `تم إلغاء حصة ${formatDate(change.date)}. أبلغ أولياء الأمور من "رسائل أولياء الأمور".`
        : `تمت إضافة الحصة التعويضية ${changeWhen(change)}.`,
    );
    this.load();
  }

  protected async undo(change: SessionChange): Promise<void> {
    if (this.busy() || !(await this.confirm.ask(`التراجع عن ${this.name(change)}؟`, 'تراجع'))) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.done.set(null);
    this.api.undo(change).subscribe({
      next: () => {
        this.busy.set(false);
        this.done.set(`تم التراجع عن ${this.name(change)}.`);
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }

  private load(): void {
    this.api.list(addDays(this.today, -daysListed), undefined, this.group().id).subscribe({
      next: (changes) => {
        this.changes.set(changes);
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
