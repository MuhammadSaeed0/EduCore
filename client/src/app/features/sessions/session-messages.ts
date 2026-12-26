import { Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { SessionChange } from '../../core/api/models';
import { SessionChangeMessage, SessionChangesApi } from '../../core/api/session-changes.api';
import { failureText } from '../../shared/errors';
import { changeWhen } from '../../shared/session-changes';
import { whatsAppLink } from '../../shared/whatsapp-reminder';

/**
 * The message about a cancelled or make-up session for every family of the group, to open in
 * WhatsApp and send one by one. The families opened are marked while the list stays open.
 */
@Component({
  selector: 'app-session-messages',
  template: `
    <dialog
      #dialog
      class="confirm form"
      (close)="change.set(null)"
      aria-labelledby="messages-title"
    >
      @if (change(); as c) {
        <h2 id="messages-title">رسائل أولياء الأمور</h2>
        <p class="muted">
          {{ c.kind === 1 ? 'إلغاء حصة' : 'حصة تعويضية' }} {{ when(c) }}. افتح كل رسالة في واتساب ثم
          اضغط إرسال.
        </p>
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <ul class="message-list">
          @for (m of messages(); track $index) {
            <li>
              <span>
                <strong>{{ m.students.join('، ') }}</strong>
                @if (m.guardianName) {
                  <span class="muted">{{ m.guardianName }}</span>
                }
              </span>
              @if (m.phone; as phone) {
                <span class="message-send">
                  @if (opened().has($index)) {
                    <span class="pill">تم الفتح</span>
                  }
                  <a
                    class="button secondary"
                    target="_blank"
                    rel="noopener noreferrer"
                    [href]="link(phone, m.text)"
                    [attr.aria-label]="'واتساب ' + m.students.join('، ')"
                    (click)="mark($index)"
                    >واتساب</a
                  >
                </span>
              } @else {
                <span class="muted">لا يوجد رقم واتساب</span>
              }
            </li>
          } @empty {
            @if (loaded()) {
              <li>لا يوجد طلاب في المجموعة في هذا اليوم.</li>
            }
          }
        </ul>
        <div class="actions">
          <button type="button" class="secondary" (click)="close()">إغلاق</button>
        </div>
      }
    </dialog>
  `,
})
export class SessionMessagesDialog {
  private readonly api = inject(SessionChangesApi);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  protected readonly change = signal<SessionChange | null>(null);
  protected readonly messages = signal<SessionChangeMessage[]>([]);
  protected readonly loaded = signal(false);
  protected readonly opened = signal<ReadonlySet<number>>(new Set());
  protected readonly error = signal<string | null>(null);
  protected readonly when = changeWhen;
  protected readonly link = whatsAppLink;

  show(change: SessionChange): void {
    this.change.set(change);
    this.messages.set([]);
    this.loaded.set(false);
    this.opened.set(new Set());
    this.error.set(null);
    this.dialog().nativeElement.showModal?.();
    this.api.messages(change).subscribe({
      next: (messages) => {
        this.messages.set(messages);
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }

  protected mark(index: number): void {
    this.opened.update((opened) => new Set(opened).add(index));
  }

  protected close(): void {
    this.dialog().nativeElement.close?.();
    this.change.set(null);
  }
}
