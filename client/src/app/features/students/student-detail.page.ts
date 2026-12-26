import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock } from '../../shared/clock';
import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { AttendanceApi } from '../../core/api/attendance.api';
import { ExamsApi, StudentExamItem, formatScore } from '../../core/api/exams.api';
import { BillingApi } from '../../core/api/billing.api';
import { GroupsApi } from '../../core/api/groups.api';
import {
  AttendanceStatus,
  Group,
  Student,
  StudentAttendanceItem,
  StudentBalance,
  StudentEnrollment,
} from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { ConfirmService } from '../../shared/confirm';
import { EndEnrollmentComponent } from '../../shared/end-enrollment';
import { failureText, readApiFailure } from '../../shared/errors';
import {
  attendanceNames,
  countOf,
  formatDate,
  formatMoney,
  formatMonth,
} from '../../shared/format';
import { JoinWaitingDialog, refusedAsFull } from '../../shared/join-waiting';
import { isFull } from '../../shared/seats';
import { siblingDiscountValue } from '../../shared/sibling-discount';
import { DateInput } from '../../shared/date-input';
import { ReportLinksComponent } from './report-links';
import { WhatsAppReminderComponent, reachableOnWhatsApp } from '../../shared/whatsapp-reminder';

/** One student: details, guardian, groups, account and attendance; enroll in or leave groups. */
@Component({
  selector: 'app-student-detail-page',
  imports: [
    CardLabelsDirective,
    DateInput,
    RouterLink,
    EndEnrollmentComponent,
    JoinWaitingDialog,
    ReportLinksComponent,
    WhatsAppReminderComponent,
  ],
  template: `
    <p><a routerLink="/students">العودة إلى الطلاب</a></p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (student(); as s) {
      <div class="page-header">
        <h1>
          {{ s.fullName }}
          @if (!s.isActive) {
            <span class="badge">مؤرشف</span>
          }
        </h1>
        <div class="actions">
          @if (auth.can(permission.students)) {
            <a class="button" [routerLink]="['/students', s.id, 'edit']">تعديل</a>
          }
          <a class="button secondary" [routerLink]="['/students', s.id, 'report']"
            >التقرير الشهري</a
          >
          @if (auth.isManager()) {
            <button type="button" class="secondary" (click)="toggleActive(s)">
              {{ s.isActive ? 'أرشفة' : 'استرجاع' }}
            </button>
          }
        </div>
      </div>

      <section class="card">
        <dl class="details">
          <dt>الصف</dt>
          <dd>{{ s.gradeName }}</dd>
          <dt>الموبايل</dt>
          <dd dir="ltr">{{ s.phone || '—' }}</dd>
          <dt>المدرسة</dt>
          <dd>{{ s.school || '—' }}</dd>
          <dt>تاريخ الالتحاق</dt>
          <dd dir="ltr">{{ date(s.joinedOn) }}</dd>
          <dt>ولي الأمر</dt>
          <dd>
            {{ s.guardianName || '—'
            }}{{ s.guardianRelation ? ' (' + s.guardianRelation + ')' : '' }}
          </dd>
          <dt>موبايل ولي الأمر</dt>
          <dd dir="ltr">{{ s.guardianPhone || '—' }}</dd>
          @if (s.notes) {
            <dt>ملاحظات</dt>
            <dd>{{ s.notes }}</dd>
          }
        </dl>
      </section>

      <section class="card" aria-labelledby="groups-title">
        <h2 id="groups-title">المجموعات</h2>

        @if (s.isActive && auth.can(permission.students)) {
          <form class="inline-form" (submit)="$event.preventDefault(); enroll(s)">
            <div class="field">
              <label for="enroll-group">تسجيل في مجموعة</label>
              <select
                id="enroll-group"
                [value]="groupId() ?? ''"
                (change)="groupId.set(toId($any($event.target).value))"
              >
                <option value="">اختر المجموعة</option>
                @for (group of availableGroups(); track group.id) {
                  <option [value]="group.id">
                    {{ group.name }} · {{ group.teacherName }}{{ full(group) ? ' · مكتملة' : '' }}
                  </option>
                }
              </select>
            </div>
            <div class="field narrow">
              <label for="enroll-date">تاريخ التسجيل</label>
              <app-date-input
                inputId="enroll-date"
                [value]="enrollDate()"
                (valueChange)="enrollDate.set($event)"
              />
            </div>
            <div class="actions">
              <button type="submit" [disabled]="busy() || groupId() === null">تسجيل</button>
            </div>
          </form>
          @if (actionError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          @if (waitingFor(); as groupName) {
            <p class="status" role="status">أُضيف إلى قائمة انتظار {{ groupName }}.</p>
          }
          @if (waitingOn()) {
            <app-join-waiting (joined)="onWaiting()" />
          }
        }

        <table appCardLabels class="data">
          <thead>
            <tr>
              <th scope="col">المجموعة</th>
              <th scope="col">تاريخ التسجيل</th>
              <th scope="col">تاريخ المغادرة</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (e of s.enrollments; track e.id) {
              <tr [class.archived]="e.leftOn !== null">
                <td>
                  <a [routerLink]="['/groups', e.groupId]">{{ e.groupName }}</a>
                </td>
                <td dir="ltr">{{ date(e.enrolledOn) }}</td>
                <td dir="ltr">{{ e.leftOn ? date(e.leftOn) : '—' }}</td>
                <td class="row-actions">
                  @if (e.leftOn === null && auth.can(permission.students)) {
                    <app-end-enrollment
                      [enrolledOn]="e.enrolledOn"
                      [busy]="busy()"
                      (ended)="end(e, $event)"
                    />
                  }
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="4">لم يسجل في أي مجموعة.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      @if (billingOn()) {
        <section class="card" aria-labelledby="account-title">
          <div class="page-header">
            <h2 id="account-title">الحساب</h2>
            <div class="actions">
              <a class="button secondary" [routerLink]="['/students', s.id, 'statement']"
                >كشف حساب للطباعة</a
              >
              @if (
                (balance()?.duePiasters ?? 0) > 0 &&
                (reachable(s.guardianPhone) || reachable(s.phone))
              ) {
                <app-whatsapp-reminder [studentId]="s.id" [studentName]="s.fullName" />
              }
              @if (auth.can(permission.payments)) {
                <a class="button" routerLink="/payments/new" [queryParams]="{ studentId: s.id }"
                  >تسجيل دفعة</a
                >
              }
            </div>
          </div>
          @if (balance(); as b) {
            <dl class="details">
              <dt>المستحق حتى الآن</dt>
              <dd>{{ money(b.duePiasters) }}</dd>
              <dt>اشتراكات شهور قادمة</dt>
              <dd>{{ money(b.upcomingPiasters) }}</dd>
              <dt>إجمالي المدفوع</dt>
              <dd>{{ money(b.paidPiasters) }}</dd>
            </dl>

            @if (b.siblingDiscount; as d) {
              @if (d.excluded || d.matched.length) {
                <div class="status sibling-discount">
                  <p>
                    @if (d.excluded) {
                      الطالب مستثنى من خصم الإخوة، ولا يُحسب أخًا لغيره.
                    } @else {
                      @if (d.applies) {
                        له خصم إخوة {{ discountValue(d.rule) }} في كل شهر جديد. محسوب أخًا لـ:
                      } @else {
                        هو الأول بين إخوته فيدفع كامل، والخصم {{ discountValue(d.rule) }} لمن بعده:
                      }
                      @for (m of d.matched; track m.studentId) {
                        <a [routerLink]="['/students', m.studentId]">{{ m.fullName }}</a>{{
                          $last ? '.' : '، '
                        }}
                      }
                    }
                  </p>
                  @if (auth.isManager()) {
                    <button
                      type="button"
                      class="secondary"
                      [disabled]="busy()"
                      (click)="excludeFromDiscount(!d.excluded)"
                    >
                      {{ d.excluded ? 'إرجاعه لخصم الإخوة' : 'استثناء من خصم الإخوة' }}
                    </button>
                  }
                </div>
              }
            }
            @if (discountError(); as message) {
              <p class="status error" role="alert">{{ message }}</p>
            }

            @if (b.siblings.length) {
              <h3 id="siblings-title">إخوة على نفس رقم ولي الأمر</h3>
              <table appCardLabels class="data siblings" aria-labelledby="siblings-title">
                <thead>
                  <tr>
                    <th scope="col">الطالب</th>
                    <th scope="col">المستحق حتى الآن</th>
                  </tr>
                </thead>
                <tbody>
                  @for (sib of b.siblings; track sib.studentId) {
                    <tr [class.archived]="!sib.isActive" [attr.data-student]="sib.studentId">
                      <td>
                        <a [routerLink]="['/students', sib.studentId]">{{ sib.fullName }}</a>
                        @if (!sib.isActive) {
                          <span class="badge">مؤرشف</span>
                        }
                      </td>
                      <td>{{ money(sib.duePiasters) }}</td>
                    </tr>
                  }
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row">المستحق على الأسرة كلها</th>
                    <td>{{ money(b.familyDuePiasters) }}</td>
                  </tr>
                </tfoot>
              </table>
              @if (b.moreSiblings) {
                <p class="muted more-siblings">
                  يظهر أول {{ b.siblings.length }} فقط، والإجمالي لهم وحدهم. راجع رقم ولي الأمر إن
                  كان مشتركًا بين أسر مختلفة.
                </p>
              }
            }

            <h3>الاشتراكات غير المدفوعة</h3>
            <table appCardLabels class="data unpaid">
              <thead>
                <tr>
                  <th scope="col">الشهر</th>
                  <th scope="col">المجموعة</th>
                  <th scope="col">المطلوب</th>
                  <th scope="col">الباقي</th>
                </tr>
              </thead>
              <tbody>
                @for (c of unpaid(); track c.id) {
                  <tr>
                    <td>{{ month(c.month) }}</td>
                    <td>{{ c.groupName }}</td>
                    <td>{{ money(c.netPiasters) }}</td>
                    <td>{{ money(c.remainingPiasters) }}</td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="4">لا توجد اشتراكات غير مدفوعة.</td>
                  </tr>
                }
              </tbody>
            </table>

            <h3>آخر المدفوعات</h3>
            <table appCardLabels class="data payments">
              <thead>
                <tr>
                  <th scope="col">رقم الإيصال</th>
                  <th scope="col">التاريخ</th>
                  <th scope="col">المبلغ</th>
                </tr>
              </thead>
              <tbody>
                @for (p of b.recentPayments; track p.id) {
                  <tr [class.archived]="p.isVoided">
                    <td>
                      <a [routerLink]="['/payments', p.id]" dir="ltr">{{ p.receiptNumber }}</a>
                      @if (p.isVoided) {
                        <span class="badge">ملغي</span>
                      }
                      @if (p.refundedPiasters > 0) {
                        <span class="badge">رُد {{ money(p.refundedPiasters) }}</span>
                      }
                    </td>
                    <td dir="ltr">{{ date(p.paidOn) }}</td>
                    <td>{{ money(p.amountPiasters) }}</td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="3">لا توجد مدفوعات.</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </section>
      }

      @if (attendanceOn()) {
        <section class="card" aria-labelledby="attendance-title">
          <div class="page-header">
            <h2 id="attendance-title">الحضور</h2>
            @if (s.isActive) {
              <div class="actions">
                <a class="button secondary" [routerLink]="['/students', s.id, 'cards']"
                  >كروت الحضور</a
                >
              </div>
            }
          </div>
          @if (attendance().length > 0) {
            <p class="counts">
              حاضر {{ attendanceCounts()[1] }} · غائب {{ attendanceCounts()[2] }} · بعذر
              {{ attendanceCounts()[3] }}
            </p>
          }
          <table appCardLabels class="data">
            <thead>
              <tr>
                <th scope="col">التاريخ</th>
                <th scope="col">المجموعة</th>
                <th scope="col">الحضور</th>
              </tr>
            </thead>
            <tbody>
              @for (a of attendance(); track a.sessionId) {
                <tr>
                  <td>
                    <a dir="ltr" [routerLink]="['/groups', a.groupId, 'attendance', a.date]">{{
                      date(a.date)
                    }}</a>
                  </td>
                  <td>
                    <a [routerLink]="['/groups', a.groupId]">{{ a.groupName }}</a>
                  </td>
                  <td [attr.data-status]="a.status">{{ attendanceNames[a.status] }}</td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="3">لم يسجل له حضور بعد.</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      @if (examsOn()) {
        <section class="card" aria-labelledby="exams-title">
          <h2 id="exams-title">الامتحانات</h2>
          <table appCardLabels class="data exam-results">
            <thead>
              <tr>
                <th scope="col">التاريخ</th>
                <th scope="col">الامتحان</th>
                <th scope="col">المجموعة</th>
                <th scope="col">الدرجة</th>
              </tr>
            </thead>
            <tbody>
              @for (x of exams(); track x.examId) {
                <tr [attr.data-exam]="x.examId">
                  <td dir="ltr">{{ date(x.heldOn) }}</td>
                  <td>
                    <a [routerLink]="['/exams', x.examId]">{{ x.title }}</a>
                  </td>
                  <td>{{ x.groupName }}</td>
                  <td>
                    {{
                      x.isAbsent
                        ? 'غائب'
                        : formatScore(x.score ?? 0) + ' من ' + formatScore(x.maxScore)
                    }}
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="4">لا توجد له نتائج امتحانات بعد.</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      @if (auth.isManager() && reportLinkOn()) {
        <app-report-links [studentId]="s.id" />
      }
    }
  `,
})
export class StudentDetailPage implements OnInit {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  private readonly api = inject(StudentsApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly attendanceApi = inject(AttendanceApi);
  private readonly examsApi = inject(ExamsApi);
  private readonly billingApi = inject(BillingApi);
  private readonly confirm = inject(ConfirmService);
  private readonly centres = inject(CentreService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  /** The student shown; changes when a link leads to another student (the page is reused). */
  private id = 0;

  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly reportLinkOn = computed(() => this.centres.hasFeature(Feature.reportLink));
  /** Without waiting lists a full group just says that it is full. */
  protected readonly waitingOn = computed(() => this.centres.hasFeature(Feature.waitingList));
  protected readonly examsOn = computed(() => this.centres.hasFeature(Feature.exams));
  protected readonly exams = signal<StudentExamItem[]>([]);
  protected readonly formatScore = formatScore;
  protected readonly billingOn = computed(() => this.centres.hasFeature(Feature.billing));
  protected readonly student = signal<Student | null>(null);
  protected readonly groups = signal<Group[]>([]);
  protected readonly attendance = signal<StudentAttendanceItem[]>([]);
  protected readonly balance = signal<StudentBalance | null>(null);
  protected readonly unpaid = computed(() =>
    (this.balance()?.charges ?? [])
      .filter((c) => c.remainingPiasters > 0)
      .sort((a, b) => a.month.localeCompare(b.month)),
  );
  protected readonly attendanceNames = attendanceNames;
  protected readonly attendanceCounts = computed(() => {
    const counts: Record<AttendanceStatus, number> = { 1: 0, 2: 0, 3: 0 };
    for (const item of this.attendance()) {
      counts[item.status]++;
    }
    return counts;
  });
  protected readonly groupId = signal<number | null>(null);
  /** Most enrolments start today, so the date starts there (the server's own default too). */
  private readonly today = inject(Clock).today();
  protected readonly enrollDate = signal(this.today);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  /** The full group the student was just put on the waiting list of. */
  protected readonly waitingFor = signal<string | null>(null);
  private readonly joinWaiting = viewChild(JoinWaitingDialog);
  protected readonly full = isFull;
  protected readonly discountError = signal<string | null>(null);

  /** Active groups the student is not currently in. */
  protected readonly availableGroups = computed(() => {
    const current = new Set(
      (this.student()?.enrollments ?? []).filter((e) => e.leftOn === null).map((e) => e.groupId),
    );
    return this.groups().filter((g) => !current.has(g.id));
  });

  ngOnInit(): void {
    this.groupsApi
      .list()
      .subscribe({ next: (groups) => this.groups.set(groups), error: () => undefined });
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      this.id = Number(params.get('id'));
      this.show();
    });
  }

  /** Clears what belonged to the previous student and loads this one. */
  private show(): void {
    this.student.set(null);
    this.attendance.set([]);
    this.exams.set([]);
    this.balance.set(null);
    this.error.set(null);
    this.actionError.set(null);
    this.waitingFor.set(null);
    this.discountError.set(null);
    this.groupId.set(null);
    this.enrollDate.set(this.today);
    const id = this.id;
    // Answers for a student no longer shown are dropped.
    const current = () => id === this.id;
    this.load();
    if (this.attendanceOn()) {
      this.attendanceApi.forStudent(id).subscribe({
        next: (items) => current() && this.attendance.set(items),
        error: () => undefined,
      });
    }
    if (this.examsOn()) {
      this.examsApi.forStudent(id).subscribe({
        next: (items) => current() && this.exams.set(items),
        error: () => undefined,
      });
    }
    if (this.billingOn()) {
      this.loadBalance();
    }
  }

  private loadBalance(): void {
    const id = this.id;
    this.billingApi.balance(id).subscribe({
      next: (balance) => id === this.id && this.balance.set(balance),
      error: () => undefined,
    });
  }

  load(): void {
    const id = this.id;
    this.api.get(id).subscribe({
      next: (student) => id === this.id && this.student.set(student),
      error: (error: unknown) => id === this.id && this.error.set(readApiFailure(error).general),
    });
  }

  enroll(student: Student): void {
    const groupId = this.groupId();
    if (groupId === null || this.busy()) {
      return;
    }
    const done = () => {
      this.groupId.set(null);
      this.enrollDate.set(this.today);
    };
    this.run(
      this.groupsApi.enroll(groupId, student.id, this.enrollDate() || null),
      done,
      (error) => {
        if (!this.waitingOn() || !refusedAsFull(error)) {
          return false;
        }
        this.joinWaiting()?.show({
          groupId,
          groupName: this.groups().find((g) => g.id === groupId)?.name ?? '',
          studentId: student.id,
          studentName: student.fullName,
        });
        return true;
      },
    );
  }

  protected onWaiting(): void {
    this.waitingFor.set(this.groups().find((g) => g.id === this.groupId())?.name ?? null);
    this.groupId.set(null);
  }

  end(enrollment: StudentEnrollment, leftOn: string | null): void {
    if (!this.busy()) {
      this.run(this.groupsApi.endEnrollment(enrollment.groupId, enrollment.id, leftOn));
    }
  }

  /** Takes the student out of the siblings discount, or back in. Charges already made stay. */
  protected excludeFromDiscount(excluded: boolean): void {
    const id = this.id;
    this.busy.set(true);
    this.discountError.set(null);
    this.billingApi.excludeFromSiblingDiscount(id, excluded).subscribe({
      next: () => {
        this.busy.set(false);
        if (id === this.id) {
          this.loadBalance();
        }
      },
      error: (error: unknown) => {
        this.busy.set(false);
        if (id === this.id) {
          this.discountError.set(failureText(error));
        }
      },
    });
  }

  async toggleActive(student: Student): Promise<void> {
    if (student.isActive) {
      const open = student.enrollments.filter((e) => e.leftOn === null).length;
      const message =
        open > 0
          ? `أرشفة الطالب "${student.fullName}"؟ سيتم إنهاء تسجيله في ${countOf(open, 'inGroups')} بتاريخ اليوم.`
          : `أرشفة الطالب "${student.fullName}"؟`;
      if (!(await this.confirm.ask(message, 'أرشفة'))) {
        return;
      }
    }
    this.api.setActive(student.id, !student.isActive).subscribe({
      next: (updated) => this.student.set(updated),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected toId(value: string): number | null {
    return value ? Number(value) : null;
  }

  protected readonly reachable = reachableOnWhatsApp;
  protected readonly discountValue = siblingDiscountValue;

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  /** Sends an enrollment change; a failure that `handled` deals with is not shown as an error. */
  private run(
    request: ReturnType<GroupsApi['enroll']>,
    done?: () => void,
    handled: (error: unknown) => boolean = () => false,
  ): void {
    this.busy.set(true);
    this.actionError.set(null);
    this.waitingFor.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        done?.();
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        if (!handled(error)) {
          this.actionError.set(failureText(error));
        }
      },
    });
  }
}
