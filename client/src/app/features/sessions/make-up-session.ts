import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { SessionChange } from '../../core/api/models';
import { SessionChangesApi, TeacherClash } from '../../core/api/session-changes.api';
import { weekdayOf } from '../../shared/clock';
import { DateInput } from '../../shared/date-input';
import { failureText } from '../../shared/errors';
import { formatDate, formatTime, toApiTime, toInputTime } from '../../shared/format';
import { ScheduledGroup } from '../../shared/session-changes';
import { changeReasonMaxLength } from './cancel-session';

/**
 * Adds one session outside the group's schedule. When the teacher already has a session at that
 * time the dialog names it, and saves only when asked again.
 */
@Component({
  selector: 'app-make-up-session',
  imports: [DateInput],
  template: `
    <dialog #dialog class="confirm form" (close)="open.set(false)" aria-labelledby="make-up-title">
      @if (open()) {
        <form (submit)="save($event)" novalidate>
          <h2 id="make-up-title">حصة تعويضية</h2>
          @if (replaceable().length) {
            <label for="make-up-replaces">بدل الحصة الملغية</label>
            <select id="make-up-replaces" (change)="replaces.set($any($event.target).value)">
              <option value="" [selected]="!replaces()">بدون</option>
              @for (c of replaceable(); track c.id) {
                <option [value]="c.date" [selected]="c.date === replaces()">
                  {{ formatDate(c.date) }}
                </option>
              }
            </select>
          }

          <label for="make-up-date">تاريخ الحصة التعويضية</label>
          <app-date-input inputId="make-up-date" [value]="date()" (valueChange)="setDate($event)" />

          <div class="field-row">
            <label>
              من
              <input
                id="make-up-start"
                type="time"
                [value]="start()"
                (input)="setTime(start, $any($event.target).value)"
              />
            </label>
            <label>
              إلى
              <input
                id="make-up-end"
                type="time"
                [value]="end()"
                (input)="setTime(end, $any($event.target).value)"
              />
            </label>
          </div>

          <label for="make-up-note">ملاحظة</label>
          <input
            id="make-up-note"
            [maxLength]="noteMaxLength"
            [value]="note()"
            (input)="note.set($any($event.target).value)"
          />

          @if (clashes().length) {
            <div class="status warning clashes" role="alert">
              <p>المدرس عنده حصة أخرى في نفس الوقت:</p>
              <ul>
                @for (c of clashes(); track c.groupId + c.startTime) {
                  <li>
                    {{ c.groupName }}، {{ formatTime(c.startTime) }} - {{ formatTime(c.endTime) }}
                    {{ c.makeUp ? '(تعويضية)' : '' }}
                  </li>
                }
              </ul>
            </div>
          }
          @if (error(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy()">
              {{ clashes().length ? 'إضافة رغم التعارض' : 'إضافة الحصة' }}
            </button>
            <button type="button" class="secondary" (click)="close()">رجوع</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class MakeUpSessionDialog {
  readonly group = input.required<ScheduledGroup>();
  /** Cancelled sessions nothing stands in for yet. */
  readonly replaceable = input<SessionChange[]>([]);
  readonly added = output<SessionChange>();

  private readonly api = inject(SessionChangesApi);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  protected readonly noteMaxLength = changeReasonMaxLength;
  protected readonly formatDate = formatDate;
  protected readonly formatTime = formatTime;
  protected readonly open = signal(false);
  protected readonly replaces = signal('');
  protected readonly date = signal('');
  protected readonly start = signal('');
  protected readonly end = signal('');
  protected readonly note = signal('');
  protected readonly clashes = signal<TeacherClash[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** Opens for a cancelled session (its hours typed in), or for a session that replaces none. */
  show(replaced?: SessionChange): void {
    const schedules = this.group().schedules;
    const usual =
      schedules.find((s) => replaced && s.day === weekdayOf(replaced.date)) ?? schedules[0];
    this.replaces.set(replaced?.date ?? '');
    this.date.set('');
    this.start.set(usual ? toInputTime(usual.startTime) : '');
    this.end.set(usual ? toInputTime(usual.endTime) : '');
    this.note.set('');
    this.clashes.set([]);
    this.error.set(null);
    this.open.set(true);
    this.dialog().nativeElement.showModal?.();
  }

  protected setDate(value: string): void {
    this.date.set(value);
    this.clashes.set([]);
  }

  /** The warning was about the time before: another one is checked again. */
  protected setTime(target: { set(value: string): void }, value: string): void {
    target.set(value);
    this.clashes.set([]);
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
    if (!this.date()) {
      this.error.set('اكتب تاريخ الحصة التعويضية.');
      return;
    }
    if (!this.start() || !this.end()) {
      this.error.set('اكتب وقت بداية الحصة ونهايتها.');
      return;
    }
    if (this.end() <= this.start()) {
      this.error.set('وقت نهاية الحصة يجب أن يكون بعد وقت بدايتها.');
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api
      .makeUp(this.group().id, {
        date: this.date(),
        startTime: toApiTime(this.start()),
        endTime: toApiTime(this.end()),
        replacesDate: this.replaces() || null,
        note: this.note().trim() || null,
        allowClash: this.clashes().length > 0,
      })
      .subscribe({
        next: (result) => {
          this.busy.set(false);
          if (result.change) {
            this.close();
            this.added.emit(result.change);
          } else {
            this.clashes.set(result.clashes);
          }
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.error.set(
            failureText(error, {
              duplicate: 'توجد حصة تعويضية مسجلة بالفعل لهذا اليوم أو بدل نفس الحصة.',
            }),
          );
        },
      });
  }
}
