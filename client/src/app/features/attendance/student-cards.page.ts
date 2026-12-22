import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AttendanceApi } from '../../core/api/attendance.api';
import { StudentCard } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { readApiFailure } from '../../shared/errors';
import { QrCodeComponent } from '../../shared/qr-code';

/**
 * Attendance cards ready to print, the size of a bank card, one per student and group: a
 * student's cards (`/students/:id/cards`), or every student in a group (`/groups/:id/cards`).
 */
@Component({
  selector: 'app-student-cards-page',
  imports: [QrCodeComponent, RouterLink],
  template: `
    <div class="page-header no-print">
      <div>
        <p>
          <a [routerLink]="groupId ? ['/groups', groupId] : ['/students', id]">
            {{ groupId ? 'العودة إلى المجموعة' : 'العودة إلى الطالب' }}
          </a>
        </p>
        <h1>كروت الحضور</h1>
        <p class="muted">
          لكل مجموعة كارت خاص بها. يمسح الموظف الكارت عند باب السنتر من صفحة «الحضور بالكارت»، فيُسجَّل
          الطالب حاضرًا في حصة اليوم.
        </p>
      </div>
      @if (cards().length) {
        <div class="actions">
          <button type="button" (click)="print()">طباعة</button>
        </div>
      }
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (loaded() && !cards().length && !error()) {
      <p class="status">
        {{ groupId ? 'لا يوجد طلاب في المجموعة الآن.' : 'الطالب غير مسجل في أي مجموعة الآن.' }}
      </p>
    }

    @if (cards().length > 1) {
      <p class="muted no-print">{{ cards().length }} كارت</p>
    }

    <div class="student-cards">
      @for (card of cards(); track card.code) {
        <article class="student-card">
          <app-qr-code
            [value]="card.code"
            [label]="'كود حضور ' + card.fullName + ' في ' + card.groupName"
          />
          <div class="student-card-text">
            <p class="student-card-centre">
              @if (centre.centre()?.branding?.logoUrl; as logo) {
                <img [src]="logo" alt="" />
              }
              <span>{{ centre.centre()?.name }}</span>
            </p>
            <p class="student-card-name">{{ card.fullName }}</p>
            <p class="student-card-group">{{ card.subjectName }} · {{ card.groupName }}</p>
            @if (card.gradeName) {
              <p class="student-card-grade">{{ card.gradeName }}</p>
            }
            <p class="student-card-code" dir="ltr">{{ card.code }}</p>
          </div>
        </article>
      }
    </div>
  `,
})
export class StudentCardsPage implements OnInit, OnDestroy {
  protected readonly centre = inject(CentreService);
  private readonly api = inject(AttendanceApi);
  private readonly doc = inject(DOCUMENT);
  private readonly route = inject(ActivatedRoute).snapshot;
  protected readonly id = Number(this.route.paramMap.get('id'));
  protected readonly groupId = this.route.data['cards'] === 'group' ? this.id : null;

  protected readonly cards = signal<StudentCard[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  private pageStyle: HTMLStyleElement | null = null;

  ngOnInit(): void {
    (this.groupId ? this.api.groupCards(this.groupId) : this.api.studentCards(this.id)).subscribe({
      next: (list) => {
        this.cards.set(list);
        this.loaded.set(true);
      },
      error: (error: unknown) => {
        this.loaded.set(true);
        this.error.set(readApiFailure(error).general);
      },
    });
  }

  ngOnDestroy(): void {
    this.pageStyle?.remove();
  }

  protected print(): void {
    // A4 sheets with small margins: two cards across, cut along their borders.
    this.pageStyle ??= this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = '@page { size: A4; margin: 10mm; }';
    window.print();
  }
}
