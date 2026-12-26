import {
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { GroupsApi } from '../../core/api/groups.api';
import { Group, WaitingEntry } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { failureText } from '../../shared/errors';
import { formatDateTime } from '../../shared/format';
import { isFull } from '../../shared/seats';
import { whatsAppLink } from '../../shared/whatsapp-reminder';

/**
 * Who is waiting for a seat in the group, in the order they came. When a seat is free the first
 * of them can be enrolled, or their family told in WhatsApp. Hidden when nobody is waiting.
 */
@Component({
  selector: 'app-waiting-list',
  imports: [RouterLink],
  template: `
    @if (group().waiting) {
      <section class="card" aria-labelledby="waiting-title">
        <h2 id="waiting-title">قائمة الانتظار</h2>
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        @if (next(); as first) {
          <p class="status">فيه مكان متاح، والدور على {{ first.studentName }}.</p>
        }
        <ol class="change-list waiting-list">
          @for (entry of entries(); track entry.id; let first = $first) {
            <li>
              <div>
                <a [routerLink]="['/students', entry.studentId]">{{ entry.studentName }}</a>
                <p class="muted">
                  من يوم <bdi dir="ltr">{{ day(entry) }}</bdi>
                  @if (entry.note) {
                    <span>، {{ entry.note }}</span>
                  }
                </p>
              </div>
              @if (canChange) {
                <div class="row-actions">
                  @if (first && next()) {
                    <button type="button" [disabled]="busy()" (click)="enroll.emit(entry)">
                      تسجيل
                    </button>
                    @if (entry.phone; as phone) {
                      <a
                        class="button secondary"
                        target="_blank"
                        rel="noopener noreferrer"
                        [href]="link(phone, entry.text)"
                        >واتساب</a
                      >
                    } @else {
                      <span class="muted">لا يوجد رقم واتساب</span>
                    }
                  }
                  <button
                    type="button"
                    class="link"
                    [attr.aria-label]="'حذف ' + entry.studentName + ' من قائمة الانتظار'"
                    [disabled]="busy()"
                    (click)="remove(entry)"
                  >
                    حذف
                  </button>
                </div>
              }
            </li>
          }
        </ol>
      </section>
    }
  `,
})
export class WaitingList {
  readonly group = input.required<Group>();
  readonly busy = input(false);
  /** The first in line is to be given the free seat. */
  readonly enroll = output<WaitingEntry>();
  /** Someone was taken off the list. */
  readonly removed = output<void>();

  private readonly api = inject(GroupsApi);
  private readonly confirm = inject(ConfirmService);
  protected readonly canChange = inject(AuthService).can(Permission.students);

  protected readonly entries = signal<WaitingEntry[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly link = whatsAppLink;

  /** The first in line, when there is a seat to give. */
  protected readonly next = computed(() =>
    this.group().isActive && !isFull(this.group()) ? (this.entries()[0] ?? null) : null,
  );

  constructor() {
    // The page reads the group again after every change, and the list with it.
    effect(() => {
      const group = this.group();
      untracked(() => (group.waiting ? this.load(group.id) : this.entries.set([])));
    });
  }

  protected day(entry: WaitingEntry): string {
    return formatDateTime(entry.createdAtUtc).slice(0, 10);
  }

  protected async remove(entry: WaitingEntry): Promise<void> {
    if (!(await this.confirm.ask(`حذف ${entry.studentName} من قائمة الانتظار؟`, 'حذف'))) {
      return;
    }
    this.error.set(null);
    this.api.stopWaiting(this.group().id, entry.id).subscribe({
      next: () => this.removed.emit(),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }

  private load(groupId: number): void {
    this.api.waiting(groupId).subscribe({
      next: (entries) => {
        this.entries.set(entries);
        this.error.set(null);
      },
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
