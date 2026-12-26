import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { Teacher } from '../../core/api/models';
import { TeachersApi } from '../../core/api/teachers.api';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { phoneSearchDigits, toWesternDigits } from '../../shared/format';
import { TeacherAccountComponent } from './teacher-account';

/**
 * Teachers of the centre. Everyone can view; managers add, edit, archive and restore, and run each
 * teacher's own sign-in account.
 */
@Component({
  selector: 'app-teachers-page',
  imports: [
    CardLabelsDirective,
    ReactiveFormsModule,
    FieldErrorsComponent,
    TeacherAccountComponent,
  ],
  template: `
    <div class="page-header">
      <h1>المدرسون</h1>
      @if (auth.isManager() && !formOpen()) {
        <button type="button" (click)="startAdd()">مدرس جديد</button>
      }
    </div>

    @if (formOpen()) {
      <form
        class="card"
        [formGroup]="form"
        (ngSubmit)="save()"
        novalidate
        aria-labelledby="teacher-form-title"
      >
        <h2 id="teacher-form-title">
          {{ editingId() === null ? 'إضافة مدرس' : 'تعديل بيانات المدرس' }}
        </h2>
        <div class="form-grid">
          <div class="field">
            <label for="teacher-name">الاسم</label>
            <input
              id="teacher-name"
              formControlName="fullName"
              maxlength="150"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="fullName" />
          </div>
          <div class="field">
            <label for="teacher-phone">الموبايل</label>
            <input
              id="teacher-phone"
              formControlName="phone"
              dir="ltr"
              inputmode="tel"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="phone" />
          </div>
          <div class="field wide">
            <label for="teacher-notes">ملاحظات</label>
            <textarea
              id="teacher-notes"
              formControlName="notes"
              rows="2"
              maxlength="1000"
            ></textarea>
            <app-field-errors [errors]="errors()" field="notes" />
          </div>
        </div>
        @if (general(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <div class="actions">
          <button type="submit" [disabled]="busy()">حفظ</button>
          <button type="button" class="secondary" (click)="closeForm()">إلغاء</button>
        </div>
      </form>
    }

    @if (accountFor(); as t) {
      <app-teacher-account [teacher]="t" (closed)="accountFor.set(null)" />
    }

    <div class="toolbar">
      <label class="search">
        <span class="visually-hidden">بحث</span>
        <input
          type="search"
          placeholder="بحث بالاسم أو الموبايل"
          [value]="search()"
          (input)="search.set($any($event.target).value)"
        />
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="includeArchived()" (change)="toggleArchived()" />
        عرض المؤرشفين
      </label>
    </div>

    @if (listError(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table appCardLabels class="data">
      <thead>
        <tr>
          <th scope="col">الاسم</th>
          <th scope="col">الموبايل</th>
          <th scope="col">ملاحظات</th>
          <th scope="col">الحالة</th>
          @if (auth.isManager()) {
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          }
        </tr>
      </thead>
      <tbody>
        @for (teacher of visible(); track teacher.id) {
          <tr [class.archived]="!teacher.isActive">
            <td>{{ teacher.fullName }}</td>
            <td dir="ltr">{{ teacher.phone }}</td>
            <td>{{ teacher.notes }}</td>
            <td>{{ teacher.isActive ? 'نشط' : 'مؤرشف' }}</td>
            @if (auth.isManager()) {
              <td class="row-actions">
                <button type="button" class="link" (click)="startEdit(teacher)">تعديل</button>
                <button type="button" class="link" (click)="toggleActive(teacher)">
                  {{ teacher.isActive ? 'أرشفة' : 'استرجاع' }}
                </button>
                @if (accountsOn()) {
                  <button type="button" class="link" (click)="openAccount(teacher)">الحساب</button>
                }
              </td>
            }
          </tr>
        } @empty {
          <tr>
            <td colspan="5">لا يوجد مدرسون.</td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class TeachersPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly api = inject(TeachersApi);
  private readonly confirm = inject(ConfirmService);
  private readonly centres = inject(CentreService);

  /** Teachers sign in on their own only where the plan has it. */
  protected readonly accountsOn = computed(() => this.centres.hasFeature(Feature.teacherAccounts));

  protected readonly teachers = signal<Teacher[]>([]);
  protected readonly search = signal('');
  protected readonly includeArchived = signal(false);
  protected readonly formOpen = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly listError = signal<string | null>(null);
  /** The teacher whose sign-in account is open. */
  protected readonly accountFor = signal<Teacher | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    fullName: '',
    phone: '',
    notes: '',
  });

  protected readonly visible = computed(() => {
    const term = toWesternDigits(this.search().trim()).toLowerCase();
    if (!term) {
      return this.teachers();
    }
    const digits = phoneSearchDigits(term);
    return this.teachers().filter((t) =>
      digits !== null ? (t.phone ?? '').includes(digits) : t.fullName.toLowerCase().includes(term),
    );
  });

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.list(this.includeArchived()).subscribe({
      next: (teachers) => this.teachers.set(teachers),
      error: (error: unknown) => this.listError.set(readApiFailure(error).general),
    });
  }

  toggleArchived(): void {
    this.includeArchived.set(!this.includeArchived());
    this.load();
  }

  startAdd(): void {
    this.editingId.set(null);
    this.form.reset({ fullName: '', phone: '', notes: '' });
    this.openForm();
  }

  startEdit(teacher: Teacher): void {
    this.editingId.set(teacher.id);
    this.form.setValue({
      fullName: teacher.fullName,
      phone: teacher.phone ?? '',
      notes: teacher.notes ?? '',
    });
    this.openForm();
  }

  closeForm(): void {
    this.formOpen.set(false);
  }

  save(): void {
    if (this.busy()) {
      return;
    }
    const { fullName, phone, notes } = this.form.getRawValue();
    const input = { fullName, phone: phone || null, notes: notes || null };
    const id = this.editingId();
    const request: Observable<Teacher> =
      id === null ? this.api.create(input) : this.api.update(id, input);

    this.busy.set(true);
    this.errors.set({});
    this.general.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.formOpen.set(false);
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }

  async toggleActive(teacher: Teacher): Promise<void> {
    if (
      teacher.isActive &&
      !(await this.confirm.ask(
        `أرشفة المدرس "${teacher.fullName}"؟ لن يظهر عند إنشاء مجموعات جديدة.`,
        'أرشفة',
      ))
    ) {
      return;
    }
    this.api.setActive(teacher.id, !teacher.isActive).subscribe({
      next: (updated) => {
        // Archiving turns the teacher's account off on the server: show it as it is now.
        if (this.accountFor()?.id === updated.id) {
          this.accountFor.set(updated);
        }
        this.load();
      },
      error: (error: unknown) => this.listError.set(readApiFailure(error).general),
    });
  }

  protected openAccount(teacher: Teacher): void {
    this.formOpen.set(false);
    this.accountFor.set(teacher);
  }

  private openForm(): void {
    this.errors.set({});
    this.general.set(null);
    this.formOpen.set(true);
  }
}
