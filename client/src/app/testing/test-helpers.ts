import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService, CurrentUser } from '../core/auth.service';

/** Signs a fake user in through the session endpoint, as the app does at start-up. */
export async function signInAs(
  role: 'Manager' | 'Employee' | 'PlatformOperator' | 'PlatformSuperAdmin',
): Promise<CurrentUser> {
  const platform = role === 'PlatformOperator' || role === 'PlatformSuperAdmin';
  const user: CurrentUser = {
    id: 1,
    fullName: role === 'Manager' ? 'Test Manager' : platform ? 'Test Platform' : 'Test Employee',
    email: null,
    phone: '01000000001',
    roles: !platform
      ? [role]
      : role === 'PlatformSuperAdmin'
        ? ['PlatformAdmin', 'PlatformSuperAdmin']
        : ['PlatformAdmin'],
    isPlatformAdmin: platform,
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
