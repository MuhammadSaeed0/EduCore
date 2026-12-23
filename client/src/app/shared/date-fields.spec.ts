import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { pickMonth, shownMonth, type } from '../testing/test-helpers';
import { vi } from 'vitest';
import { DateInput, parseTypedDate } from './date-input';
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

describe('parseTypedDate', () => {
  it('reads day first with any separator, Arabic digits, and a pasted ISO date', () => {
    expect(parseTypedDate('20/12/2026')).toBe('2026-12-20');
    expect(parseTypedDate('5-1-2026')).toBe('2026-01-05');
    expect(parseTypedDate(' 05.01.2026 ')).toBe('2026-01-05');
    expect(parseTypedDate('5 1 2026')).toBe('2026-01-05');
    expect(parseTypedDate('٢٠/١٢/٢٠٢٦')).toBe('2026-12-20');
    expect(parseTypedDate('2026-12-20')).toBe('2026-12-20');
    expect(parseTypedDate('2026/1/5')).toBe('2026-01-05');
    expect(parseTypedDate('')).toBe('');
  });

  it('refuses what is not a real date with a four-digit year', () => {
    for (const text of [
      '31/02/2026',
      '29/02/2025',
      '00/12/2026',
      '20/13/2026',
      '20/12/26',
      '20/12',
      'abc',
      '20/12/0202',
    ]) {
      expect(parseTypedDate(text)).toBeNull();
    }
    expect(parseTypedDate('29/02/2028')).toBe('2028-02-29');
  });
});

describe('DateInput', () => {
  const field = (el: HTMLElement, id: string) => el.querySelector<HTMLInputElement>(`#${id}`)!;

  it('shows dd/mm/yyyy in one text field and keeps ISO', async () => {
    const { fixture, host, el } = await render();
    const input = field(el, 'day');
    expect(input.type).toBe('text');
    expect(input.dir).toBe('ltr');
    expect(input.inputMode).toBe('numeric');
    expect(input.placeholder).toBe('dd/mm/yyyy');
    expect(input.value).toBe('20/12/2026');
    expect(el.querySelector('.date-text')).toBeNull();
    expect(el.querySelector(`#${input.getAttribute('aria-describedby')}`)!.textContent).toBe(
      'يوم/شهر/سنة',
    );

    // A whole date is taken at once, the year typed last.
    type(input, '1/12/2026');
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-01');
    input.dispatchEvent(new Event('blur'));
    expect(input.value).toBe('01/12/2026');
  });

  it('turns back a date after max, or one that is not a date, once typing is over', async () => {
    const { fixture, host, el } = await render();
    const input = field(el, 'day');
    type(input, '25/12/2026');
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-20');
    input.dispatchEvent(new Event('blur'));
    expect(input.value).toBe('20/12/2026');

    type(input, '31/02/2026');
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-20');
    expect(input.value).toBe('20/12/2026');
  });

  it('waits for a pause before taking a date still being typed', async () => {
    const { fixture, host, el } = await render();
    vi.useFakeTimers();
    try {
      const input = field(el, 'day');
      for (const text of ['1', '1/', '1/1', '1/12', '1/12/2', '1/12/20', '1/12/202']) {
        type(input, text);
        expect(host.day()).toBe('2026-12-20');
      }
      // Pausing on a part-typed date changes nothing and leaves the text as typed.
      vi.advanceTimersByTime(1000);
      expect(host.day()).toBe('2026-12-20');
      expect(input.value).toBe('1/12/202');

      // A year-first date typed slowly (2026-12-5) is taken at the pause.
      type(input, '2026-12-5');
      expect(host.day()).toBe('2026-12-20');
      vi.advanceTimersByTime(1000);
      fixture.detectChanges();
      expect(host.day()).toBe('2026-12-05');
    } finally {
      vi.useRealTimers();
    }
  });

  it('opens the browser calendar from the button and Alt+ArrowDown, and takes the day picked', async () => {
    const { fixture, host, el } = await render();
    const input = field(el, 'day');
    const native = el.querySelector<HTMLInputElement>('app-date-input input[type=date]')!;
    expect(native.tabIndex).toBe(-1);
    expect(native.getAttribute('aria-hidden')).toBe('true');
    expect(native.max).toBe('2026-12-20');
    const showPicker = vi.fn();
    native.showPicker = showPicker;

    const button = el.querySelector<HTMLButtonElement>('app-date-input button.date-calendar')!;
    expect(button.getAttribute('aria-label')).toBe('اختيار من التقويم');
    button.click();
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', altKey: true }));
    expect(showPicker).toHaveBeenCalledTimes(2);

    native.value = '2026-12-03';
    native.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(host.day()).toBe('2026-12-03');
    expect(input.value).toBe('03/12/2026');
    expect(document.activeElement).toBe(input);
  });

  it('works as a form control, empty included', async () => {
    const { fixture, host, el } = await render();
    const input = field(el, 'joined');
    expect(input.value).toBe('05/03/2026');

    type(input, '');
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
    expect(host.joined.value).toBe('');
    expect(host.joined.touched).toBe(true);

    host.joined.setValue('2026-04-01');
    await fixture.whenStable();
    expect(input.value).toBe('01/04/2026');

    host.joined.disable();
    await fixture.whenStable();
    expect(input.disabled).toBe(true);
    expect(
      el.querySelector<HTMLButtonElement>('app-date-input:last-of-type button')!.disabled,
    ).toBe(true);
  });
});
