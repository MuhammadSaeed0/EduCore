import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import {
  ReminderList,
  ReminderRow,
  ReminderStudent,
  RemindersApi,
} from '../../core/api/reminders.api';
import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock } from '../../shared/clock';
import { failureText } from '../../shared/errors';
import { countOf, formatDateTime, formatMoney, formatMonth } from '../../shared/format';
import { MonthPicker } from '../../shared/month-picker';
import { openWhatsApp } from '../../shared/whatsapp-reminder';
import { ReportTabsComponent } from './report-tabs';

type Filter = 'todo' | 'done' | 'all';

/** A family for as long as it is on the page: its WhatsApp number, or its first student without one. */
function keyOf(row: ReminderRow): string {
  return row.whatsAppNumber ?? `student-${row.students[0].id}`;
}

/** Everyone who owes was named in a reminder; one sent for a sibling alone leaves the rest to do. */
function isDone(row: ReminderRow): boolean {
  return row.students.every((s) => s.reminded);
}

/**
 * The month's payment reminders, one guardian after the other: siblings share a message with the
 * total, opening WhatsApp marks the family for everyone at the centre, and «التالي» goes to the
 * next one. Whether the message was sent is not known, so the page only says WhatsApp was opened.
 */
@Component({
  selector: 'app-reminders-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CardLabelsDirective, MonthPicker, ReportTabsComponent, RouterLink],
  template: `
    <div class="page-header">
      <h1>تذكيرات الدفع</h1>
    </div>
    <app-report-tabs />

    <div class="toolbar">
      <label>
        المستحق حتى شهر
        <app-month-picker [value]="month()" [max]="thisMonth" (valueChange)="setMonth($event)" />
      </label>
      <label>
        عرض
        <select id="reminders-filter" (change)="setFilter($any($event.target).value)">
          <option value="todo" [selected]="filter() === 'todo'">
            بدون تذكير ({{ rows().length - done() }})
          </option>
          <option value="done" [selected]="filter() === 'done'">
            اتفتح لهم واتساب ({{ done() }})
          </option>
          <option value="all" [selected]="filter() === 'all'">الكل ({{ rows().length }})</option>
        </select>
      </label>
    </div>

    @if (loadError(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <div class="table-scroll">
      <table appCardLabels class="data compact reminders">
        <thead>
          <tr>
            <th scope="col">ولي الأمر</th>
            <th scope="col">الطلاب</th>
            <th scope="col">الموبايل</th>
            <th scope="col">المتبقي</th>
            <th scope="col">آخر تذكير</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (r of shown(); track key(r)) {
            <tr [attr.data-student]="r.students[0].id" [class.current]="key(r) === current()">
              <td class="phone-head guardian">{{ r.guardianName || 'ولي أمر بدون اسم' }}</td>
              <td class="phone-meta students">
                @for (s of r.students; track s.id) {
                  <span class="student">
                    <a [routerLink]="['/students', s.id]">{{ s.fullName }}</a>
                    @if (!s.isActive) {
                      &ngsp;<span class="badge">مؤرشف</span>
                    }
                    @if (r.students.length > 1) {
                      &ngsp;<span class="muted">{{ money(s.remainingPiasters) }}</span>
                    }
                  </span>
                  &ngsp;
                }
              </td>
              <td class="phone-meta">
                @if (r.phone) {
                  <a class="tel" [href]="'tel:' + r.phone" dir="ltr">{{ r.phone }}</a>
                }
              </td>
              <td class="phone-key remaining">{{ money(r.remainingPiasters) }}</td>
              <td class="phone-meta last">
                @if (r.last; as last) {
                  <span class="pill" [class.positive]="isDone(r)" [class.warning]="!isDone(r)"
                    >اتفتح الواتساب</span
                  >&ngsp; <span dir="ltr">{{ time(last.createdAtUtc) }}</span> · {{ last.byName }}
                  @if (last.amountPiasters !== r.remainingPiasters) {
                    · بمبلغ {{ money(last.amountPiasters) }}
                  }
                  @if (!isDone(r)) {
                    · لم يشمل {{ notReminded(r) }}
                  }
                } @else {
                  <span class="muted">لم يُفتح بعد</span>
                }
              </td>
              <td class="row-actions">
                @if (r.whatsAppNumber) {
                  <button
                    type="button"
                    class="open-whatsapp"
                    [class.secondary]="isDone(r)"
                    [disabled]="busy()"
                    [attr.aria-label]="'فتح واتساب لولي أمر ' + names(r)"
                    (click)="open(r)"
                  >
                    فتح واتساب
                  </button>
                  @if (r.last && undoable().has(r.last.id)) {
                    <button
                      type="button"
                      class="secondary undo"
                      [disabled]="busy()"
                      [attr.aria-label]="'تراجع عن تذكير ولي أمر ' + names(r)"
                      (click)="undo(r.last.id)"
                    >
                      تراجع
                    </button>
                  }
                } @else {
                  <span class="muted">لا يوجد موبايل لواتساب</span>
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="6">{{ emptyText() }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>

    @if (rows().length) {
      <section class="reminders-bar" aria-label="الباقي من التذكيرات">
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <p class="counts" aria-live="polite">{{ leftText() }}</p>
        <button type="button" class="next" [disabled]="!nextRow()" (click)="goToNext()">
          التالي
        </button>
      </section>
      <p class="muted reminders-note">
        النظام يفتح الرسالة جاهزة، والإرسال من واتساب نفسه. الإخوة لهم رسالة واحدة بالإجمالي.
      </p>
    }
  `,
})
export class RemindersPage implements OnInit, OnDestroy {
  private readonly api = inject(RemindersApi);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private request: Subscription | null = null;
  private readonly timers = new Set<ReturnType<typeof setTimeout>>();

  protected readonly thisMonth = inject(Clock).today().slice(0, 7);
  protected readonly month = signal(this.thisMonth);
  protected readonly filter = signal<Filter>('todo');
  private readonly list = signal<ReminderList | null>(null);
  /** Families reminded while «بدون تذكير» is shown: they keep their place until the view changes. */
  private readonly kept = signal<ReadonlySet<string>>(new Set());
  /** The family last opened or gone to; «التالي» goes on from it. */
  protected readonly current = signal<string | null>(null);
  /** Reminders the signed-in person can still take back. */
  protected readonly undoable = signal<ReadonlySet<number>>(new Set());
  protected readonly busy = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly rows = computed(() => this.list()?.rows ?? []);
  protected readonly done = computed(() => this.rows().filter(isDone).length);
  protected readonly shown = computed(() => {
    const filter = this.filter();
    const kept = this.kept();
    return this.rows().filter(
      (r) => filter === 'all' || (filter === 'done') === isDone(r) || kept.has(keyOf(r)),
    );
  });

  /** The next family shown that can be reached and was not reminded, going round from the end. */
  protected readonly nextRow = computed(() => {
    const rows = this.shown();
    const at = rows.findIndex((r) => keyOf(r) === this.current());
    return [...rows.slice(at + 1), ...rows.slice(0, at + 1)].find(
      (r) => r.whatsAppNumber && !isDone(r),
    );
  });

  protected readonly leftText = computed(() => {
    const rows = this.rows();
    const left = rows.filter((r) => r.whatsAppNumber && !isDone(r));
    const unreachable = rows.filter((r) => !r.whatsAppNumber).length;
    const amount = left.reduce((sum, r) => sum + r.remainingPiasters, 0);
    return [
      left.length
        ? `باقي ${countOf(left.length, 'guardians')} · ${formatMoney(amount)}`
        : 'تم فتح واتساب للجميع',
      ...(unreachable ? [`بدون موبايل: ${unreachable}`] : []),
    ].join(' · ');
  });

  protected readonly emptyText = computed(() => {
    if (this.list() === null) {
      return this.loadError() ? 'تعذر تحميل القائمة.' : 'جاري التحميل…';
    }
    return this.rows().length
      ? 'لا يوجد أحد في هذا العرض.'
      : `لا يوجد مبالغ مستحقة حتى ${formatMonth(this.month())}.`;
  });

  protected readonly key = keyOf;
  protected readonly isDone = isDone;
  protected readonly money = formatMoney;
  protected readonly time = formatDateTime;

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
    this.clearTimers();
  }

  protected names(row: ReminderRow): string {
    return this.join(row.students);
  }

  protected notReminded(row: ReminderRow): string {
    return this.join(row.students.filter((s) => !s.reminded));
  }

  protected setMonth(month: string): void {
    this.month.set(month);
    this.list.set(null);
    this.error.set(null);
    this.startView();
    this.load();
  }

  protected setFilter(filter: Filter): void {
    this.filter.set(filter);
    this.startView();
  }

  protected open(row: ReminderRow): void {
    const month = this.month();
    const key = keyOf(row);
    this.busy.set(true);
    this.error.set(null);
    this.current.set(key);
    openWhatsApp(this.api.open(month, row.students[0].id, row.last?.id ?? null)).subscribe({
      next: (opened) => {
        this.busy.set(false);
        if (this.month() !== month) {
          return;
        }
        this.keep(key);
        if (keyOf(opened.row) !== key || (this.request && !this.request.closed)) {
          // The guardian's number changed meanwhile, or an older list is on its way.
          this.load();
          return;
        }
        this.list.update(
          (list) =>
            list && {
              ...list,
              rows: list.rows.map((r) => (keyOf(r) === key ? opened.row : r)),
            },
        );
        this.offerUndo([opened.row]);
      },
      error: (error: unknown) => {
        this.keep(key);
        this.fail(error);
      },
    });
  }

  protected undo(id: number): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.undo(id).subscribe({
      next: () => {
        this.busy.set(false);
        this.load();
      },
      error: (error: unknown) => this.fail(error),
    });
  }

  /** Brings the next family into view, with its button ready for Enter. */
  protected goToNext(): void {
    const next = this.nextRow();
    if (!next) {
      return;
    }
    this.current.set(keyOf(next));
    const row = this.host.nativeElement.querySelector<HTMLElement>(
      `tr[data-student="${next.students[0].id}"]`,
    );
    row?.scrollIntoView?.({ block: 'center' });
    row?.querySelector<HTMLElement>('.open-whatsapp')?.focus({ preventScroll: true });
  }

  private join(students: readonly ReminderStudent[]): string {
    return students.map((s) => s.fullName).join(' و');
  }

  /** Reads the month again; the list shown stays until the answer comes. */
  private load(): void {
    this.request?.unsubscribe();
    this.loadError.set(null);
    this.request = this.api.list(this.month()).subscribe({
      next: (list) => {
        this.list.set(list);
        this.clearTimers();
        this.undoable.set(new Set());
        this.offerUndo(list.rows);
      },
      error: (error: unknown) => this.loadError.set(failureText(error)),
    });
  }

  private startView(): void {
    this.kept.set(new Set());
    this.current.set(null);
  }

  private keep(key: string): void {
    this.kept.update((kept) => new Set(kept).add(key));
  }

  /** Says why, and when the server knows better than the page, shows what it has. */
  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(failureText(error));
    if (error instanceof HttpErrorResponse && (error.status === 404 || error.status === 409)) {
      this.load();
    }
  }

  private offerUndo(rows: readonly ReminderRow[]): void {
    for (const { last } of rows) {
      if (!last || last.undoSeconds <= 0) {
        continue;
      }
      this.undoable.update((ids) => new Set(ids).add(last.id));
      const timer = setTimeout(() => {
        this.timers.delete(timer);
        this.undoable.update((ids) => new Set([...ids].filter((id) => id !== last.id)));
      }, last.undoSeconds * 1000);
      this.timers.add(timer);
    }
  }

  private clearTimers(): void {
    this.timers.forEach((timer) => clearTimeout(timer));
    this.timers.clear();
  }
}
