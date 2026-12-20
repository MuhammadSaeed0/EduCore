import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformApi } from '../../core/api/platform.api';
import { PlatformCentreSummary } from '../../core/api/models';
import { readApiFailure } from '../../shared/errors';
import { centreStatusNames, planName } from '../../shared/format';

/** All centres on the platform, with their plan, status and primary domain. */
@Component({
  selector: 'app-platform-centres-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <div class="page-header">
      <h1>السناتر</h1>
      <a class="button" routerLink="/centres/new">سنتر جديد</a>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table appCardLabels class="data card">
      <thead>
        <tr>
          <th scope="col">السنتر</th>
          <th scope="col">المعرّف</th>
          <th scope="col">الخطة</th>
          <th scope="col">الحالة</th>
          <th scope="col">النطاق الأساسي</th>
        </tr>
      </thead>
      <tbody>
        @for (c of centres() ?? []; track c.id) {
          <tr>
            <td>
              <a [routerLink]="['/centres', c.id]">{{ c.name }}</a>
            </td>
            <td dir="ltr">{{ c.slug }}</td>
            <td>{{ plan(c.planCode) }}</td>
            <td [attr.data-status]="c.status">{{ statusNames[c.status] }}</td>
            <td dir="ltr">{{ c.primaryHostName ?? '—' }}</td>
          </tr>
        } @empty {
          <tr>
            <td colspan="5">{{ centres() === null ? 'جاري التحميل…' : 'لا توجد سناتر بعد.' }}</td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class PlatformCentresPage implements OnInit {
  private readonly api = inject(PlatformApi);

  protected readonly centres = signal<PlatformCentreSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly statusNames = centreStatusNames;

  ngOnInit(): void {
    this.api.centres().subscribe({
      next: (centres) => this.centres.set(centres),
      error: (error: unknown) => {
        this.centres.set([]);
        this.error.set(readApiFailure(error).general);
      },
    });
  }

  protected plan(code: string): string {
    return planName(code);
  }
}
