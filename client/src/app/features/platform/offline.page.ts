import { Component, OnInit, inject, signal, viewChild } from '@angular/core';
import {
  OfflineCode,
  OfflineCodeList,
  OfflineCopyApi,
  OfflineOverview,
} from '../../core/api/offline-copy.api';
import { failureText } from '../../shared/errors';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { OfflineCheckComponent } from './offline-check';
import { OfflineCodesComponent } from './offline-codes';
import { OfflineKeyComponent } from './offline-key';
import { OfflineNewCodeComponent } from './offline-new-code';
import { OfflinePackageComponent } from './offline-package';

/**
 * The offline copy, sold and run from the platform site: activation codes, the key that signs them
 * and the file customers get. Accounts with full access only.
 */
@Component({
  selector: 'app-offline-page',
  imports: [
    OfflineCheckComponent,
    OfflineCodesComponent,
    OfflineKeyComponent,
    OfflineNewCodeComponent,
    OfflinePackageComponent,
  ],
  template: `
    <div class="page-header">
      <h1>النسخة الأوفلاين</h1>
    </div>
    <p class="muted">
      اعمل كود تفعيل لكل عميل يشتري البرنامج الذي يعمل بدون إنترنت، ونزّل الملف الذي ترسله له.
    </p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }
    @if (overview(); as o) {
      <app-offline-key
        [overview]="o"
        [(signingKey)]="signingKey"
        (changed)="overview.set($event)"
      />
      @if (signingKey(); as key) {
        <app-offline-new-code [signingKey]="key" (added)="add($event)" />
      }
      <app-offline-codes [list]="codes()" (importedCodes)="loadCodes()" />
      <app-offline-package [file]="o.package" (changed)="overview.set($event)" />
      <app-offline-check [publicKey]="o.publicKey" />
    }
  `,
})
export class OfflinePage implements OnInit, HasUnsavedChanges {
  private readonly api = inject(OfflineCopyApi);
  private readonly newCode = viewChild(OfflineNewCodeComponent);

  protected readonly overview = signal<OfflineOverview | null>(null);
  protected readonly codes = signal<OfflineCodeList | null>(null);
  protected readonly error = signal<string | null>(null);
  /** Held by this page alone, so it goes with the page. */
  protected readonly signingKey = signal<CryptoKey | null>(null);

  ngOnInit(): void {
    this.api.overview().subscribe({
      next: (overview) => this.overview.set(overview),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
    this.loadCodes();
  }

  hasUnsavedChanges(): boolean {
    return this.newCode()?.hasUnsavedChanges() ?? false;
  }

  protected loadCodes(): void {
    this.api.codes().subscribe({
      next: (codes) => this.codes.set(codes),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }

  /** The new code goes on top; the list is not read again for it. */
  protected add(code: OfflineCode): void {
    this.codes.update((list) => ({
      codes: [code, ...(list?.codes ?? [])],
      total: (list?.total ?? 0) + 1,
    }));
  }
}
