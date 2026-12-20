import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { pickMonth, shownMonth, type } from '../testing/test-helpers';
import { DateInput } from './date-input';
import { MonthPicker } from './month-picker';

@Component({
  imports: [MonthPicker, DateInput, ReactiveFormsModule],
  template: `
    <app-month-picker [value]="month()" max="2026-12" (valueChange)="month.set($event)" />
    <app-date-input inputId="day" [(value)]="day" max="2026-12-20" />
    <app-date-input inputId="joined" [formControl]="joined" />
  `,
})
class Host {
  readonly month = signal('2026-12');
  readonly day = signal('2026-12-20');
  readonly joined = new FormControl<string>('2026-03-05');
}

async function render() {
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  return { fixture, host: fixture.componentInstance, el: fixture.nativeElement as HTMLElement };
}

describe('MonthPicker', () => {
  it('shows the month in Arabic and hands back the ISO month', async () => {
    const { fixture, host, el } = await render();
    const picker = el.querySelector('app-month-picker')!;
    const [month, year] = Array.from(picker.querySelectorAll('select'));
    expect(picker.getAttribute('role')).toBe('group');
    expect(picker.getAttribute('aria-label')).toBe('الشهر');
    expect(month.selectedOptions[0].textContent!.trim()).toBe('ديسمبر');
    expect(year.value).toBe('2026');
    expect(Array.from(year.options).map((o) => o.value)).toEqual([
      '2026',
      '2025',
      '2024',
      '2023',
      '2022',
      '2021',
    ]);

    pickMonth(picker, '2025-11');
    await fixture.whenStable();
    expect(host.month()).toBe('2025-11');
    expect(shownMonth(picker)).toBe('2025-11');
    expect(month.selectedOptions[0].textContent!.trim()).toBe('نوفمبر');
  });

  it('keeps to the latest month allowed', async () => {
    const { fixture, host, el } = await render();
    host.month.set('2026-06');
    await fixture.whenStable();
    const picker = el.querySelector('app-month-picker')!;
    const [month] = Array.from(picker.querySelectorAll('select'));
    expect(month.options[11].disabled).toBe(false);

    // Back to 2025 then forward again: a month after max moves to max.
    host.month.set('2025-12');
    await fixture.whenStable();
    const year = picker.querySelectorAll('select')[1];
    year.value = '2026';
    year.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(host.month()).toBe('2026-12');
  });
});

describe('DateInput', () => {
  it('writes the date as dd/mm/yyyy beside the field and keeps ISO', async () => {
    const { fixture, host, el } = await render();
    const input = el.querySelector<HTMLInputElement>('#day')!;
    const text = input.nextElementSibling!;
    expect(input.type).toBe('date');
    expect(input.value).toBe('2026-12-20');
    expect(text.textContent!.trim()).toBe('20/12/2026');
    expect(input.getAttribute('aria-describedby')).toBe(text.id);

    type(input, '2026-12-01');
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-01');
    expect(text.textContent!.trim()).toBe('01/12/2026');
  });

  it('turns back a date after max', async () => {
    const { fixture, host, el } = await render();
    const input = el.querySelector<HTMLInputElement>('#day')!;
    type(input, '2026-12-25');
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-20');
    expect(input.value).toBe('2026-12-20');
  });

  it('waits while a year is still being typed, digit by digit', async () => {
    const { fixture, host, el } = await render();
    const input = el.querySelector<HTMLInputElement>('#day')!;
    input.dispatchEvent(new KeyboardEvent('keydown', { key: '2' }));
    for (const value of ['0002-12-05', '0020-12-05', '0202-12-05']) {
      type(input, value);
      await fixture.whenStable();
      expect(host.day()).toBe('2026-12-20');
      expect(input.value).toBe(value);
    }
    type(input, '2026-12-05');
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-05');
  });

  it('takes a typed date once typing stops, not at each step', async () => {
    const { fixture, host, el } = await render();
    const input = el.querySelector<HTMLInputElement>('#day')!;
    input.dispatchEvent(new KeyboardEvent('keydown', { key: '1' }));
    for (const value of ['2026-01-20', '2026-12-20', '2026-12-01', '2026-12-15']) {
      type(input, value);
      await fixture.whenStable();
      expect(host.day()).toBe('2026-12-20');
    }
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-15');

    // Enter takes it too, and an unfinished year is turned back once typing is over.
    input.dispatchEvent(new KeyboardEvent('keydown', { key: '2' }));
    type(input, '0020-12-15');
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-15');
    expect(input.value).toBe('2026-12-15');
  });

  it('works as a form control, empty included', async () => {
    const { fixture, host, el } = await render();
    const input = el.querySelector<HTMLInputElement>('#joined')!;
    expect(input.value).toBe('2026-03-05');
    expect(el.textContent).toContain('05/03/2026');

    type(input, '');
    await fixture.whenStable();
    expect(host.joined.value).toBe('');
    expect(input.getAttribute('aria-describedby')).toBeNull();

    host.joined.setValue('2026-04-01');
    await fixture.whenStable();
    expect(input.value).toBe('2026-04-01');
    expect(el.textContent).toContain('01/04/2026');
  });
});
