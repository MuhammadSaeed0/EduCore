import { Component, computed, inject, input, output, signal } from '@angular/core';
import { Clock } from './clock';
import { DateInput } from './date-input';

/**
 * "End" action for an enrollment. Opens in place with an optional leaving date,
 * so the user confirms (and can pick the date) before anything is sent. The parent hides it
 * once the enrollment has ended.
 */
@Component({
  selector: 'app-end-enrollment',
  imports: [DateInput],
  template: `
    @if (open()) {
      <span class="end-enrollment">
        <label>
          تاريخ المغادرة
          <app-date-input
            [min]="enrolledOn()"
            [value]="leftOn() ?? defaultDate()"
            (valueChange)="leftOn.set($event)"
          />
        </label>
        <button type="button" class="danger" [disabled]="busy()" (click)="confirm()">
          تأكيد الإنهاء
        </button>
        <button type="button" class="link" (click)="open.set(false)">إلغاء</button>
      </span>
    } @else {
      <button type="button" class="link" (click)="open.set(true)">إنهاء</button>
    }
  `,
})
export class EndEnrollmentComponent {
  /** "yyyy-MM-dd"; the leaving date cannot be earlier. */
  readonly enrolledOn = input.required<string>();
  readonly busy = input(false);
  /** The chosen leaving date, or null for today. */
  readonly ended = output<string | null>();

  private readonly today = inject(Clock).today();
  protected readonly open = signal(false);
  /** Null until the user picks a date. */
  protected readonly leftOn = signal<string | null>(null);
  /** Shown before a pick: today, or the enrolment's first day if that is still ahead. */
  protected readonly defaultDate = computed(() =>
    this.enrolledOn() > this.today ? this.enrolledOn() : this.today,
  );

  protected confirm(): void {
    this.ended.emit(this.leftOn() || this.defaultDate());
  }
}
