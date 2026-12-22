import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, map } from 'rxjs';
import { AttendanceApi } from '../../core/api/attendance.api';
import { StudentCard } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { QrCodeComponent } from '../../shared/qr-code';

/** "123456789012" → "1234 5678 9012", easier to read out or type by hand. */
export function groupedCode(code: string): string {
  return code.replace(/(\d{4})(?=\d)/g, '$1 ');
}

/**
 * Attendance cards ready to print, the size of a bank card: one student's
 * (`/students/:id/card`), or every student in a group (`/groups/:id/cards`).
 */
@Component({
  selector: 'app-student-cards-page',
  imports: [QrCodeComponent, RouterLink],
  template: `
    <div class="page-header no-print">
      <div>
        <p>
          <a [routerLink]="back()">{{ backLabel() }}</a>
        </p>
        <h1>{{ groupId ? 'كروت الحضور' : 'كارت الحضور' }}</h1>
        <p class="muted">
          يمسح الموظف الكارت عند باب السنتر من صفحة «الحضور بالكارت»، فيُسجَّل الطالب حاضرًا في حصة
          اليوم.
        </p>
      </div>
      @if (cards().length) {
        <div class="actions">
          <button type="button" (click)="print()">طباعة</button>
          @if (!groupId) {
            <button type="button" class="secondary" (click)="renew()" [disabled]="busy()">
              كارت جديد بدل المفقود
            </button>
          }
        </div>
      }
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }
    @if (notice(); as message) {
      <p class="status success no-print" role="status">{{ message }}</p>
    }

    @if (loaded() && !cards().length && !error()) {
      <p class="status">لا يوجد طلاب في المجموعة الآن.</p>
    }

    @if (groupId && cards().length) {
      <p class="muted no-print">{{ cards().length }} كارت</p>
    }

    <div class="student-cards">
      @for (card of cards(); track card.studentId) {
        <article class="student-card">
          <app-qr-code [value]="card.cardCode" [label]="'كود حضور ' + card.fullName" />
          <div class="student-card-text">
            <p class="student-card-centre">
              @if (centre.centre()?.branding?.logoUrl; as logo) {
                <img [src]="logo" alt="" />
              }
              <span>{{ centre.centre()?.name }}</span>
            </p>
            <p class="student-card-name">{{ card.fullName }}</p>
            @if (card.gradeName) {
              <p class="student-card-grade">{{ card.gradeName }}</p>
            }
            <p class="student-card-code" dir="ltr">{{ grouped(card.cardCode) }}</p>
          </div>
        </article>
      }
    </div>
  `,
})
export class StudentCardsPage implements OnInit, OnDestroy {
  protected readonly centre = inject(CentreService);
  private readonly api = inject(AttendanceApi);
  private readonly confirm = inject(ConfirmService);
  private readonly doc = inject(DOCUMENT);
  private readonly params = inject(ActivatedRoute).snapshot.paramMap;
  private readonly kind = inject(ActivatedRoute).snapshot.data['cards'] as 'student' | 'group';
  private readonly id = Number(this.params.get('id'));
  protected readonly groupId = this.kind === 'group' ? this.id : null;

  protected readonly cards = signal<StudentCard[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  private pageStyle: HTMLStyleElement | null = null;

  ngOnInit(): void {
    const cards: Observable<StudentCard[]> = this.groupId
      ? this.api.groupCards(this.groupId)
      : this.api.card(this.id).pipe(map((card) => [card]));
    cards.subscribe({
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

  protected back(): unknown[] {
    return this.groupId ? ['/groups', this.groupId] : ['/students', this.id];
  }

  protected backLabel(): string {
    return this.groupId ? 'العودة إلى المجموعة' : 'العودة إلى الطالب';
  }

  protected grouped(code: string): string {
    return groupedCode(code);
  }

  protected print(): void {
    // A4 sheets with small margins: two cards across, cut along their borders.
    this.pageStyle ??= this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = '@page { size: A4; margin: 10mm; }';
    window.print();
  }

  protected async renew(): Promise<void> {
    const card = this.cards()[0];
    if (
      !card ||
      this.busy() ||
      !(await this.confirm.ask(
        `سيصدر كود جديد لكارت ${card.fullName}، ويتوقف الكارت القديم عن العمل. هل تريد المتابعة؟`,
        'كارت جديد',
      ))
    ) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    this.api.renewCard(card.studentId).subscribe({
      next: (renewed) => {
        this.busy.set(false);
        this.cards.set([renewed]);
        this.notice.set('صدر كارت جديد. اطبعه وسلّمه للطالب؛ الكارت القديم لم يعد يعمل.');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }
}
