import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { GroupsApi } from '../core/api/groups.api';
import { WaitingEntry } from '../core/api/models';
import { failureText, readApiFailure } from './errors';

export const waitingNoteMaxLength = 200;

export interface WaitingOffer {
  groupId: number;
  groupName: string;
  studentId: number;
  studentName: string;
}

/** The server refused an enrolment because every seat is taken. */
export function refusedAsFull(error: unknown): boolean {
  return (
    error instanceof HttpErrorResponse &&
    (readApiFailure(error).fields['groupId'] ?? []).includes('group_full')
  );
}

/** Says that the group is full, and offers its waiting list instead. */
@Component({
  selector: 'app-join-waiting',
  template: `
    <dialog #dialog class="confirm form" (close)="offer.set(null)" aria-labelledby="waiting-offer">
      @if (offer(); as o) {
        <form (submit)="save($event, o)" novalidate>
          <h2 id="waiting-offer">المجموعة مكتملة</h2>
          <p>
            لا يوجد مكان في {{ o.groupName }} حاليًا. يمكن إضافة {{ o.studentName }} لقائمة الانتظار،
            ويظهر الاسم في صفحة المجموعة أول ما يفضى مكان.
          </p>
          <label for="waiting-note">ملاحظة (اختياري)</label>
          <input
            id="waiting-note"
            autocomplete="off"
            [maxLength]="noteMaxLength"
            [value]="note()"
            (input)="note.set($any($event.target).value)"
          />
          @if (error(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy()">إضافة لقائمة الانتظار</button>
            <button type="button" class="secondary" (click)="close()">رجوع</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class JoinWaitingDialog {
  readonly joined = output<WaitingEntry>();

  private readonly api = inject(GroupsApi);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  protected readonly noteMaxLength = waitingNoteMaxLength;
  protected readonly offer = signal<WaitingOffer | null>(null);
  protected readonly note = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  show(offer: WaitingOffer): void {
    this.offer.set(offer);
    this.note.set('');
    this.error.set(null);
    this.dialog().nativeElement.showModal?.();
  }

  protected close(): void {
    this.dialog().nativeElement.close?.();
    this.offer.set(null);
  }

  protected save(event: Event, offer: WaitingOffer): void {
    event.preventDefault();
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.wait(offer.groupId, offer.studentId, this.note().trim() || null).subscribe({
      next: (entry) => {
        this.busy.set(false);
        this.close();
        this.joined.emit(entry);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(
          failureText(error, { duplicate: 'الطالب في قائمة انتظار المجموعة بالفعل.' }),
        );
      },
    });
  }
}
