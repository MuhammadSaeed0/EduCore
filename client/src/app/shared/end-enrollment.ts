import { Component, input, output, signal } from '@angular/core';

/**
 * "End" action for an enrollment. Opens in place with an optional leaving date,
 * so the user confirms (and can pick the date) before anything is sent. The parent hides it
 * once the enrollment has ended.
 */
@Component({
  selector: 'app-end-enrollment',
  template: `
    @if (open()) {
      <span class="end-enrollment">
        <label>
          تاريخ المغادرة
          <input
            type="date"
            dir="ltr"
            [min]="enrolledOn()"
            [value]="leftOn()"
            (input)="leftOn.set($any($event.target).value)"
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

  protected readonly open = signal(false);
  protected readonly leftOn = signal('');

  protected confirm(): void {
    this.ended.emit(this.leftOn() || null);
  }
}
