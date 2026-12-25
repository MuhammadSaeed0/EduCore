import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { Observable, defer, tap } from 'rxjs';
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
 * Asks the server for a message and opens it in WhatsApp. Subscribe at the click: the new tab is
 * opened there and then, so the browser does not block it as a pop-up, and closed again when the
 * server refuses.
 */
export function openWhatsApp<T extends { phone: string; text: string }>(
  request: Observable<T>,
): Observable<T> {
  return defer(() => {
    const tab = window.open('', '_blank');
    return request.pipe(
      tap({
        next: (message) => {
          const link = whatsAppLink(message.phone, message.text);
          if (tab) {
            tab.opener = null;
            tab.location.href = link;
          } else {
            window.location.href = link;
          }
        },
        error: () => tab?.close(),
      }),
    );
  });
}

/**
 * A button that opens WhatsApp with a reminder to the student's guardian: what is owed, or,
 * given a month, that month's absences. The server
 * builds the text and records the reminder; the staff member presses send in WhatsApp.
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
    const month = this.absencesIn();
    const request: Observable<{ phone: string; text: string }> = month
      ? this.api.prepareAbsence(this.studentId(), month)
      : this.api.prepare(this.studentId());
    openWhatsApp(request).subscribe({
      next: () => this.busy.set(false),
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }
}
