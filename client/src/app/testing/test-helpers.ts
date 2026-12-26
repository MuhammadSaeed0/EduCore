import { HttpHeaders } from '@angular/common/http';
import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { expect, vi } from 'vitest';
import { SessionChange } from '../core/api/models';
import { AuthService, CurrentUser, PlatformLevel } from '../core/auth.service';
import { PermissionKey, frontDesk, permissionList } from '../core/permissions';

/**
 * Signs a fake user in through the session endpoint, as the app does at start-up. An employee has
 * the front-desk permissions unless others are given; a manager has them all; a teacher none.
 */
export async function signInAs(
  /**
   * `PlatformSuperAdmin` is the platform's owner, `PlatformFull` another account with full access,
   * `PlatformOperator` an operator (centres and billing) and `PlatformViewer` a view-only account.
   */
  role:
    | 'Manager'
    | 'Employee'
    | 'Teacher'
    | 'PlatformOperator'
    | 'PlatformSuperAdmin'
    | 'PlatformFull'
    | 'PlatformViewer',
  permissions?: readonly PermissionKey[],
  /** For a manager: how far their say reaches; the centre's owner unless given. */
  managerLevel: 'owner' | 'master' | 'manager' = 'owner',
): Promise<CurrentUser> {
  const platformLevels: Record<string, PlatformLevel> = {
    PlatformSuperAdmin: 'owner',
    PlatformFull: 'full',
    PlatformOperator: 'centres',
    PlatformViewer: 'viewer',
  };
  const platformLevel = platformLevels[role] ?? null;
  const platform = platformLevel !== null;
  const user: CurrentUser = {
    id: 1,
    fullName:
      role === 'Manager'
        ? 'Test Manager'
        : role === 'Teacher'
          ? 'Test Teacher'
          : platform
            ? 'Test Platform'
            : 'Test Employee',
    email: null,
    phone: '01000000001',
    roles: !platform
      ? [role]
      : platformLevel === 'owner' || platformLevel === 'full'
        ? ['PlatformAdmin', 'PlatformSuperAdmin']
        : platformLevel === 'viewer'
          ? ['PlatformAdmin', 'PlatformViewer']
          : ['PlatformAdmin'],
    isPlatformAdmin: platform,
    permissions: [
      ...(permissions ??
        (role === 'Manager'
          ? permissionList.map((p) => p.key)
          : role === 'Employee'
            ? frontDesk
            : [])),
    ],
    managerLevel: role === 'Manager' ? managerLevel : null,
    platformLevel,
  };
  const session = firstValueFrom(TestBed.inject(AuthService).session());
  TestBed.inject(HttpTestingController)
    .expectOne('/api/auth/session')
    .flush({ authenticated: true, user });
  await session;
  return user;
}

/** Types into an input or textarea and notifies Angular. */
export function type(element: HTMLInputElement | HTMLTextAreaElement, value: string): void {
  element.value = value;
  element.dispatchEvent(new Event('input'));
}

/** Picks an option of a select by its visible text and notifies Angular. */
export function choose(select: HTMLSelectElement, text: string): void {
  const option = Array.from(select.options).find((o) => o.textContent?.trim() === text);
  if (!option) {
    throw new Error(`No option "${text}" in select #${select.id}`);
  }
  select.value = option.value;
  select.dispatchEvent(new Event('change'));
}

/**
 * Picks "yyyy-MM" in an app-month-picker: the year first, then the month,
 * as a person would, firing a change for each select that moves.
 */
export function pickMonth(picker: Element, value: string): void {
  const [year, month] = value.split('-').map(Number);
  const [monthSelect, yearSelect] = Array.from(picker.querySelectorAll('select'));
  if (yearSelect.value !== String(year)) {
    yearSelect.value = String(year);
    yearSelect.dispatchEvent(new Event('change'));
  }
  monthSelect.value = String(month);
  monthSelect.dispatchEvent(new Event('change'));
}

/** The "yyyy-MM" an app-month-picker shows, read from its two selects. */
export function shownMonth(picker: Element): string {
  const [monthSelect, yearSelect] = Array.from(picker.querySelectorAll('select'));
  return `${yearSelect.value}-${monthSelect.value.padStart(2, '0')}`;
}

/** The list's "تصدير Excel" button, or undefined when the page does not offer it. */
export function exportButton(el: HTMLElement): HTMLButtonElement | undefined {
  return el.querySelector<HTMLButtonElement>('app-export-button button') ?? undefined;
}

/**
 * Clicks the list's export button and answers the export request, checking it asks for exactly
 * `url` (the list's current filters); returns the name the file was saved under.
 */
export async function exportList(
  el: HTMLElement,
  url: string,
  fileName = 'list-alnoor-2026-12-13.csv',
): Promise<string> {
  const saved: string[] = [];
  const created = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x');
  const revoked = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
  const clicked = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
    this: HTMLAnchorElement,
  ) {
    saved.push(this.download);
  });
  try {
    exportButton(el)!.click();
    const request = TestBed.inject(HttpTestingController).expectOne(url);
    expect(request.request.method).toBe('POST');
    request.flush(new Blob(['\uFEFFcsv']), {
      headers: new HttpHeaders({ 'Content-Disposition': `attachment; filename="${fileName}"` }),
    });
    await Promise.resolve();
    return saved[0] ?? '';
  } finally {
    created.mockRestore();
    revoked.mockRestore();
    clicked.mockRestore();
  }
}

/**
 * Answers a page's question about cancelled and make-up sessions, when it asked: none by default,
 * as in most specs.
 */
export function answerSessionChanges(changes: SessionChange[] = []): void {
  TestBed.inject(HttpTestingController)
    .match((r) => r.method === 'GET' && r.url.endsWith('/session-changes'))
    .forEach((r) => r.flush(changes));
}
