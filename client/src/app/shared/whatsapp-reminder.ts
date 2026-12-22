import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { RemindersApi } from '../core/api/reminders.api';
import { failureText } from './errors';

/**
 * Whether WhatsApp can reach a stored phone, like the server decides: an Egyptian mobile
 * (01x, 11 digits) or a number already in international form. Landlines are not.
 */
export function reachableOnWhatsApp(phone: string | null | undefined): boolean {
  if (!phone) {
    return false;
  }
  return /^01[0125]\d{8}$/.test(phone) || /^[1-9]\d{9,14}$/.test(phone);
}

/** The wa.me link that opens a chat with the number and the text typed in, ready to send. */
export function whatsAppLink(phone: string, text: string): string {
  return `https://wa.me/${phone}?text=${encodeURIComponent(text)}`;
}

/**
 * A button that opens WhatsApp with a reminder to the student's guardian: what is owed, or,
 * given a month, that month's absences. The server
 * builds the text and records the reminder; the staff member presses send in WhatsApp.
 * The new tab is opened at the click, so the browser does not block it as a pop-up.
 */
@Component({
  selector: 'app-whatsapp-reminder',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'whatsapp-reminder' },
  template: `
    <button
      type="button"
      class="secondary"
      [disabled]="busy()"
      [attr.aria-label]="
        'تذكير ولي أمر ' +
        studentName() +
        (absencesIn() ? ' بالغياب على واتساب' : ' بالدفع على واتساب')
      "
      (click)="open()"
    >
      واتساب
    </button>
    @if (error(); as message) {
      <span class="status error" role="alert">{{ message }}</span>
    }
  `,
})
export class WhatsAppReminderComponent {
  readonly studentId = input.required<number>();
  readonly studentName = input('');
  /** "yyyy-MM": remind about this month's absences instead of money owed. */
  readonly absencesIn = input<string | null>(null);

  private readonly api = inject(RemindersApi);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected open(): void {
    this.error.set(null);
    this.busy.set(true);
    const tab = window.open('', '_blank');
    const month = this.absencesIn();
    const request: Observable<{ phone: string; text: string }> = month
      ? this.api.prepareAbsence(this.studentId(), month)
      : this.api.prepare(this.studentId());
    request.subscribe({
      next: (reminder) => {
        this.busy.set(false);
        const link = whatsAppLink(reminder.phone, reminder.text);
        if (tab) {
          tab.opener = null;
          tab.location.href = link;
        } else {
          window.location.href = link;
        }
      },
      error: (error: unknown) => {
        this.busy.set(false);
        tab?.close();
        this.error.set(failureText(error));
      },
    });
  }
}
