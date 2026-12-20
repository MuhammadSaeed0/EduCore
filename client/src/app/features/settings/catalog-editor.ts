import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { CatalogApi } from '../../core/api/catalog.api';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';

interface CatalogItem {
  id: number;
  name: string;
  sortOrder?: number;
  isActive: boolean;
}

export type CatalogKind = 'grades' | 'subjects';

const labels: Record<CatalogKind, { title: string; one: string }> = {
  grades: { title: 'الصفوف الدراسية', one: 'الصف' },
  subjects: { title: 'المواد', one: 'المادة' },
};

/** Add, rename, reorder (grades), archive and restore the centre's grades or subjects. */
@Component({
  selector: 'app-catalog-editor',
  imports: [CardLabelsDirective, ReactiveFormsModule, FieldErrorsComponent],
  template: `
    <section class="card" [attr.aria-labelledby]="kind() + '-title'">
      <h2 [id]="kind() + '-title'">{{ label().title }}</h2>

      <form class="inline-form" [formGroup]="form" (ngSubmit)="save()" novalidate>
        <div class="field">
          <label [for]="kind() + '-name'">اسم {{ label().one }}</label>
          <input [id]="kind() + '-name'" formControlName="name" maxlength="100" />
          <app-field-errors [errors]="errors()" field="name" />
        </div>
        @if (kind() === 'grades') {
          <div class="field narrow">
            <label [for]="kind() + '-order'">الترتيب</label>
            <input
              [id]="kind() + '-order'"
              type="number"
              formControlName="sortOrder"
              min="0"
              max="10000"
              dir="ltr"
            />
            <app-field-errors [errors]="errors()" field="sortOrder" />
          </div>
        }
        <div class="actions">
          <button type="submit" [disabled]="busy()">
            {{ editingId() === null ? 'إضافة' : 'حفظ التعديل' }}
          </button>
          @if (editingId() !== null) {
            <button type="button" class="secondary" (click)="reset()">إلغاء</button>
          }
        </div>
      </form>
      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <label class="toggle">
        <input type="checkbox" [checked]="includeArchived()" (change)="toggleArchived()" />
        عرض المؤرشف
      </label>

      <table appCardLabels class="data">
        <thead>
          <tr>
            <th scope="col">{{ label().one }}</th>
            @if (kind() === 'grades') {
              <th scope="col">الترتيب</th>
            }
            <th scope="col">الحالة</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (item of items(); track item.id) {
            <tr [class.archived]="!item.isActive">
              <td>{{ item.name }}</td>
              @if (kind() === 'grades') {
                <td>{{ item.sortOrder }}</td>
              }
              <td>{{ item.isActive ? 'نشط' : 'مؤرشف' }}</td>
              <td class="row-actions">
                <button type="button" class="link" (click)="edit(item)">تعديل</button>
                <button type="button" class="link" (click)="toggleActive(item)">
                  {{ item.isActive ? 'أرشفة' : 'استرجاع' }}
                </button>
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="4">لا توجد عناصر.</td>
            </tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class CatalogEditorComponent implements OnInit {
  readonly kind = input.required<CatalogKind>();

  private readonly api = inject(CatalogApi);
  private readonly confirm = inject(ConfirmService);

  protected readonly items = signal<CatalogItem[]>([]);
  protected readonly includeArchived = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({ name: '', sortOrder: 0 });

  protected label() {
    return labels[this.kind()];
  }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    const request: Observable<CatalogItem[]> =
      this.kind() === 'grades'
        ? this.api.grades(this.includeArchived())
        : this.api.subjects(this.includeArchived());
    request.subscribe({
      next: (items) => this.items.set(items),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  toggleArchived(): void {
    this.includeArchived.set(!this.includeArchived());
    this.load();
  }

  edit(item: CatalogItem): void {
    this.editingId.set(item.id);
    this.form.setValue({ name: item.name, sortOrder: item.sortOrder ?? 0 });
    this.errors.set({});
    this.general.set(null);
  }

  reset(): void {
    this.editingId.set(null);
    this.form.reset({ name: '', sortOrder: this.nextSortOrder() });
    this.errors.set({});
  }

  save(): void {
    if (this.busy()) {
      return;
    }
    const { name, sortOrder } = this.form.getRawValue();
    const id = this.editingId();
    const request: Observable<unknown> =
      this.kind() === 'grades'
        ? id === null
          ? this.api.createGrade(name, Number(sortOrder))
          : this.api.updateGrade(id, name, Number(sortOrder))
        : id === null
          ? this.api.createSubject(name)
          : this.api.updateSubject(id, name);

    this.busy.set(true);
    this.errors.set({});
    this.general.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.reset();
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

  async toggleActive(item: CatalogItem): Promise<void> {
    if (
      item.isActive &&
      !(await this.confirm.ask(`أرشفة "${item.name}"؟ لن يظهر في الاختيارات الجديدة.`, 'أرشفة'))
    ) {
      return;
    }
    const request: Observable<unknown> =
      this.kind() === 'grades'
        ? this.api.setGradeActive(item.id, !item.isActive)
        : this.api.setSubjectActive(item.id, !item.isActive);
    request.subscribe({
      next: () => this.load(),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  private nextSortOrder(): number {
    const max = Math.max(0, ...this.items().map((i) => i.sortOrder ?? 0));
    return this.kind() === 'grades' ? max + 10 : 0;
  }
}
