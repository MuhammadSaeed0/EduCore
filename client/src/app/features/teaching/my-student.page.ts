import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { formatScore } from '../../core/api/exams.api';
import { TeacherStudentHistory, TeachingApi } from '../../core/api/teaching.api';
import { readApiFailure } from '../../shared/errors';
import { attendanceNames, formatDate } from '../../shared/format';

/** A student's attendance and marks in one of the teacher's groups (nothing from other groups). */
@Component({
  selector: 'app-my-student-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <p><a [routerLink]="['/groups', groupId]">العودة إلى المجموعة</a></p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (history(); as h) {
      <div class="page-header">
        <h1>{{ h.fullName }}</h1>
      </div>

      <section class="card">
        <dl class="details">
          <dt>المجموعة</dt>
          <dd>{{ h.groupName }}</dd>
          @if (h.phone) {
            <dt>الموبايل</dt>
            <dd dir="ltr">{{ h.phone }}</dd>
          }
        </dl>
      </section>

      @if (attendanceOn()) {
        <section class="card" aria-labelledby="attendance-title">
          <h2 id="attendance-title">الحضور</h2>
          <table appCardLabels class="data">
            <thead>
              <tr>
                <th scope="col">التاريخ</th>
                <th scope="col">الحالة</th>
              </tr>
            </thead>
            <tbody>
              @for (a of h.attendance; track a.sessionId) {
                <tr>
                  <td dir="ltr">{{ date(a.date) }}</td>
                  <td>{{ names[a.status] }}</td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="2">لم يسجل له حضور في هذه المجموعة.</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      @if (examsOn()) {
        <section class="card" aria-labelledby="exams-title">
          <h2 id="exams-title">الامتحانات</h2>
          <table appCardLabels class="data">
            <thead>
              <tr>
                <th scope="col">الامتحان</th>
                <th scope="col">التاريخ</th>
                <th scope="col">الدرجة</th>
              </tr>
            </thead>
            <tbody>
              @for (e of h.exams; track e.examId) {
                <tr>
                  <td>
                    <a [routerLink]="['/exams', e.examId]">{{ e.title }}</a>
                  </td>
                  <td dir="ltr">{{ date(e.heldOn) }}</td>
                  <td>
                    @if (e.isAbsent) {
                      غائب
                    } @else if (e.score === null) {
                      —
                    } @else {
                      {{ score(e.score) }} من {{ score(e.maxScore) }}
                    }
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="3">لا توجد امتحانات له في هذه المجموعة.</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }
    }
  `,
})
export class MyStudentPage implements OnInit {
  private readonly api = inject(TeachingApi);
  private readonly centres = inject(CentreService);
  private readonly params = inject(ActivatedRoute).snapshot.paramMap;

  protected readonly groupId = Number(this.params.get('id'));
  private readonly studentId = Number(this.params.get('studentId'));
  protected readonly names = attendanceNames;
  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly examsOn = computed(() => this.centres.hasFeature(Feature.exams));
  protected readonly history = signal<TeacherStudentHistory | null>(null);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.api.student(this.groupId, this.studentId).subscribe({
      next: (history) => this.history.set(history),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected score(value: number): string {
    return formatScore(value);
  }
}
