import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { PageReload } from '../core/page-reload';
import { UpdateService } from '../core/update.service';
import { AppNoticesComponent } from './app-notices';

describe('AppNoticesComponent', () => {
  const ready = signal(false);
  const reload = vi.fn();

  async function render() {
    TestBed.configureTestingModule({
      providers: [
        { provide: UpdateService, useValue: { ready } },
        { provide: PageReload, useValue: { reload } },
      ],
    });
    const fixture = TestBed.createComponent(AppNoticesComponent);
    await fixture.whenStable();
    return fixture;
  }

  afterEach(() => {
    ready.set(false);
    window.dispatchEvent(new Event('online'));
  });

  it('shows nothing while all is well', async () => {
    const fixture = await render();
    expect((fixture.nativeElement as HTMLElement).textContent!.trim()).toBe('');
  });

  it('offers a reload when a new version is ready, and never reloads by itself', async () => {
    const fixture = await render();
    const el = fixture.nativeElement as HTMLElement;
    ready.set(true);
    await fixture.whenStable();
    expect(el.querySelector('[role=status]')!.textContent).toContain('يوجد تحديث');
    expect(reload).not.toHaveBeenCalled();
    el.querySelector('button')!.click();
    expect(reload).toHaveBeenCalledTimes(1);
  });

  it('says so while the device has no connection, and stops when it is back', async () => {
    const fixture = await render();
    const el = fixture.nativeElement as HTMLElement;
    window.dispatchEvent(new Event('offline'));
    await fixture.whenStable();
    expect(el.querySelector('[data-notice="offline"]')!.textContent).toContain(
      'لا يوجد اتصال بالإنترنت',
    );
    window.dispatchEvent(new Event('online'));
    await fixture.whenStable();
    expect(el.querySelector('[data-notice="offline"]')).toBeNull();
  });
});
