import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import { ActivatedRoute, ParamMap, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import {
  AbsenceGroup,
  AbsenceQuery,
  AbsenceReport,
  AbsenceRow,
  Group,
} from '../../core/api/models';
import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { countOf, formatDate, formatMonth } from '../../shared/format';
import { MonthPicker } from '../../shared/month-picker';
import { WhatsAppReminderComponent, reachableOnWhatsApp } from '../../shared/whatsapp-reminder';
import { ReportTabsComponent } from './report-tabs';

/**
 * Who missed sessions in a month, most absences first, for the front desk to call or message
 * the guardians. Counted only in the active groups each student is still in.
 */
@Component({
  selector: 'app-absences-page',
  imports: [
    ExportButtonComponent,
    CardLabelsDirective,
    MonthPicker,
    RouterLink,
    ReportTabsComponent,
    WhatsAppReminderComponent,
  ],
  template: `
    <div class="page-header">
      <h1>الغياب</h1>
      <app-export-button
        url="/api/reports/absences/export"
        fileName="absences.csv"
        [params]="exportParams()"
      />
    </div>
    <app-report-tabs />

    <div class="toolbar">
      <label>
        الشهر
        <app-month-picker
          [value]="query().month"
          [max]="thisMonth"
          (valueChange)="update({ month: $event })"
        />
      </label>
      <label>
        المجموعة
        <select id="absences-group" (change)="setGroup($any($event.target).value)">
          <option value="" [selected]="query().groupId === null">كل المجموعات</option>
          @for (g of groups(); track g.id) {
            <option [value]="g.id" [selected]="query().groupId === g.id">{{ g.name }}</option>
          }
        </select>
      </label>
      <label>
        عدد مرات الغياب
        <select id="absences-min" (change)="update({ minAbsences: +$any($event.target).value })">
          @for (n of minimums; track n) {
            <option [value]="n" [selected]="query().minAbsences === n">
              {{ n === 1 ? 'مرة أو أكثر' : n + ' مرات أو أكثر' }}
            </option>
          }
        </select>
      </label>
      <label class="toggle">
        <input
          id="absences-consecutive"
          type="checkbox"
          [checked]="query().consecutiveOnly"
          (change)="update({ consecutiveOnly: $any($event.target).checked })"
        />
        الغياب المتتالي فقط
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <p class="counts">
        {{ r.items.length ? countOf(r.items.length) + ' في ' + monthName(r.month) : '' }}
      </p>
    }

    <div class="table-scroll">
      <table appCardLabels class="data compact absences">
        <thead>
          <tr>
            <th scope="col">الطالب</th>
            <th scope="col">الصف</th>
            <th scope="col">بدون عذر</th>
            <th scope="col">بعذر</th>
            <th scope="col">متتالي</th>
            <th scope="col">المجموعات</th>
            <th scope="col">آخر حضور</th>
            <th scope="col">ولي الأمر</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (a of report()?.items ?? []; track a.studentId) {
            <tr [attr.data-student]="a.studentId" [class.consecutive]="a.consecutive">
              <td class="phone-head">
                <a [routerLink]="['/students', a.studentId]">{{ a.fullName }}</a>
              </td>
              <td class="phone-head">{{ a.gradeName }}</td>
              <td class="phone-key absent">{{ a.absent }}</td>
              <td class="phone-grid excused">{{ a.excused }}</td>
              <td class="phone-grid run">
                @if (a.consecutive) {
                  <span class="pill warning">{{ a.longestRun }} متتالية</span>
                } @else {
                  <span class="muted">لا</span>
                }
              </td>
              <td class="phone-meta groups">{{ groupsText(a.groups) }}</td>
              <td class="phone-meta last">
                @if (a.lastPresentOn) {
                  <span dir="ltr">{{ date(a.lastPresentOn) }}</span>
                } @else {
                  <span class="muted">لم يحضر بعد</span>
                }
              </td>
              <td class="phone-meta guardian">
                @if (a.guardianName) {
                  <span class="guardian-name">{{ a.guardianName }}</span>
                }
                @if (a.guardianPhone) {
                  <a class="tel" [href]="'tel:' + a.guardianPhone" dir="ltr">{{
                    a.guardianPhone
                  }}</a>
                } @else if (a.phone) {
                  <a class="tel" [href]="'tel:' + a.phone" dir="ltr">{{ a.phone }}</a>
                }
              </td>
              <td class="row-actions">
                @if (a.absent > 0 && reachable(a)) {
                  <app-whatsapp-reminder
                    [studentId]="a.studentId"
                    [studentName]="a.fullName"
                    [absencesIn]="query().month"
                  />
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="9">
                {{
                  report() === null
                    ? 'جاري التحميل…'
                    : 'لا يوجد طلاب بهذا القدر من الغياب في هذا الشهر.'
                }}
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>
    <p class="muted absences-note">
      يُحسب الغياب في المجموعات التي ما زال الطالب فيها فقط. المتتالي:
      {{ sessions(report()?.consecutive ?? 2) }} أو أكثر بدون عذر وراء بعضها في نفس المجموعة.
    </p>
  `,
})
export class AbsencesPage implements OnInit, OnDestroy {
  private readonly api = inject(AttendanceApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly route = inject(ActivatedRoute);
  private request: Subscription | null = null;
  private address: Subscription | null = null;

  protected readonly thisMonth = inject(Clock).today().slice(0, 7);
  protected readonly minimums = [1, 2, 3, 4, 5];
  protected readonly query = signal<AbsenceQuery>({
    month: this.thisMonth,
    groupId: null,
    minAbsences: 2,
    consecutiveOnly: false,
  });
  protected readonly report = signal<AbsenceReport | null>(null);
  /** The report's filters now, for the export. */
  protected readonly exportParams = computed(() => {
    const q = this.query();
    return {
      month: q.month,
      groupId: q.groupId,
      minAbsences: q.minAbsences,
      consecutiveOnly: q.consecutiveOnly || null,
      consecutive: q.consecutive ?? null,
    };
  });
  protected readonly groups = signal<Group[]>([]);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.groupsApi.list().subscribe({
      next: (groups) => this.groups.set(groups.filter((g) => g.isActive)),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.address = this.route.queryParamMap.subscribe((params) => {
      this.query.update((q) => ({ ...q, ...linked(params) }));
      this.load();
    });
  }

  ngOnDestroy(): void {
    this.address?.unsubscribe();
    this.request?.unsubscribe();
  }

  protected update(change: Partial<AbsenceQuery>): void {
    this.query.update((q) => ({ ...q, ...change }));
    this.load();
  }

  protected setGroup(value: string): void {
    this.update({ groupId: value ? Number(value) : null });
  }

  private load(): void {
    this.request?.unsubscribe();
    this.error.set(null);
    this.report.set(null);
    this.request = this.api.absences(this.query()).subscribe({
      next: (report) => this.report.set(report),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  /** "رياضيات أولى: 2 + 1 بعذر، فيزياء: 1" */
  protected groupsText(groups: AbsenceGroup[]): string {
    return groups
      .map((g) => `${g.groupName}: ${g.absent}${g.excused ? ` + ${g.excused} بعذر` : ''}`)
      .join('، ');
  }

  protected reachable(a: AbsenceRow): boolean {
    return reachableOnWhatsApp(a.guardianPhone) || reachableOnWhatsApp(a.phone);
  }

  protected countOf(count: number): string {
    return countOf(count, 'students');
  }

  protected sessions(count: number): string {
    return countOf(count, 'sessions');
  }

  protected monthName(month: string): string {
    return formatMonth(month);
  }

  protected date(value: string): string {
    return formatDate(value);
  }
}

/** `?consecutive=3`, from the bell: only those absent that many sessions in a row (2 to 10). */
function linked(params: ParamMap): Partial<AbsenceQuery> {
  const consecutive = Number(params.get('consecutive'));
  return Number.isInteger(consecutive) && consecutive >= 2 && consecutive <= 10
    ? { consecutive, consecutiveOnly: true }
    : {};
}
