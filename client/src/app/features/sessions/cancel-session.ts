import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { SessionChange } from '../../core/api/models';
import { SessionChangesApi } from '../../core/api/session-changes.api';
import { Clock, addDays, weekdayOf } from '../../shared/clock';
import { DateInput } from '../../shared/date-input';
import { failureText } from '../../shared/errors';
import { ScheduledGroup } from '../../shared/session-changes';
import { meetingDaysText } from '../attendance/scheduled-days';

export const changeReasonMaxLength = 200;

/** Asks for the date and the reason, and cancels the group's sessions that day. */
@Component({
  selector: 'app-cancel-session',
  imports: [DateInput],
  template: `
    <dialog #dialog class="confirm form" (close)="open.set(false)" aria-labelledby="cancel-title">
      @if (open()) {
        <form (submit)="save($event)" novalidate>
          <h2 id="cancel-title">إلغاء حصة</h2>
          <label for="cancel-date">تاريخ الحصة</label>
          <app-date-input inputId="cancel-date" [value]="date()" (valueChange)="date.set($event)" />
          <p class="muted">مواعيد المجموعة: {{ days() }}. تُلغى حصة المجموعة في اليوم كله.</p>

          <label for="cancel-reason">سبب الإلغاء</label>
          <input
            id="cancel-reason"
            aria-describedby="cancel-reason-hint"
            [maxLength]="reasonMaxLength"
            [value]="reason()"
            (input)="reason.set($any($event.target).value)"
          />
          <p id="cancel-reason-hint" class="muted">يظهر السبب في رسالة أولياء الأمور.</p>

          @if (error(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" class="danger" [disabled]="busy()">إلغاء الحصة</button>
            <button type="button" class="secondary" (click)="close()">رجوع</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class CancelSessionDialog {
  readonly group = input.required<ScheduledGroup>();
  readonly cancelled = output<SessionChange>();

  private readonly api = inject(SessionChangesApi);
  private readonly today = inject(Clock).today();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  protected readonly reasonMaxLength = changeReasonMaxLength;
  protected readonly open = signal(false);
  protected readonly date = signal('');
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** Opens on the given date, else on the group's next session from today. */
  show(date?: string): void {
    this.date.set(date ?? this.nextSession());
    this.reason.set('');
    this.error.set(null);
    this.open.set(true);
    this.dialog().nativeElement.showModal?.();
  }

  protected days(): string {
    return meetingDaysText(new Set(this.group().schedules.map((s) => s.day))) || 'لم تحدد بعد';
  }

  protected close(): void {
    this.dialog().nativeElement.close?.();
    this.open.set(false);
  }

  protected save(event: Event): void {
    event.preventDefault();
    if (this.busy()) {
      return;
    }
    const reason = this.reason().trim();
    if (!this.date()) {
      this.error.set('اكتب تاريخ الحصة.');
      return;
    }
    if (!reason) {
      this.error.set('اكتب سبب الإلغاء.');
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.cancel(this.group().id, this.date(), reason).subscribe({
      next: (change) => {
        this.busy.set(false);
        this.close();
        this.cancelled.emit(change);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error, { duplicate: 'حصة هذا اليوم ملغية بالفعل.' }));
      },
    });
  }

  private nextSession(): string {
    const days = new Set(this.group().schedules.map((s) => s.day));
    for (let i = 0; i < 7; i++) {
      const day = addDays(this.today, i);
      if (days.has(weekdayOf(day))) {
        return day;
      }
    }
    return this.today;
  }
}
