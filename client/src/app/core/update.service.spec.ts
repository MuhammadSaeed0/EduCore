import { TestBed } from '@angular/core/testing';
import { SwUpdate } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { UpdateService } from './update.service';

describe('UpdateService', () => {
  const hour = 60 * 60 * 1000;
  const versionUpdates = new Subject<{ type: string }>();
  const unrecoverable = new Subject<{ type: string; reason: string }>();
  const checkForUpdate = vi.fn(() => Promise.resolve(false));

  function service(isEnabled = true) {
    TestBed.configureTestingModule({
      providers: [
        {
          provide: SwUpdate,
          useValue: { isEnabled, versionUpdates, unrecoverable, checkForUpdate },
        },
      ],
    });
    return TestBed.inject(UpdateService);
  }

  beforeEach(() => {
    vi.useFakeTimers();
    checkForUpdate.mockClear();
  });
  afterEach(() => vi.useRealTimers());

  it('says a new version is ready only once it is fully downloaded', () => {
    const updates = service();
    versionUpdates.next({ type: 'VERSION_DETECTED' });
    versionUpdates.next({ type: 'VERSION_INSTALLATION_FAILED' });
    expect(updates.ready()).toBe(false);
    versionUpdates.next({ type: 'VERSION_READY' });
    expect(updates.ready()).toBe(true);
  });

  it('asks for a reload when the stored copy can no longer work', () => {
    const updates = service();
    unrecoverable.next({ type: 'UNRECOVERABLE_STATE', reason: 'gone' });
    expect(updates.ready()).toBe(true);
  });

  it('looks for a new version about once an hour while the page is in view', async () => {
    service();
    document.dispatchEvent(new Event('visibilitychange'));
    expect(checkForUpdate).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(hour + hour / 4);
    expect(checkForUpdate).toHaveBeenCalledTimes(1);

    // Coming back to the page asks too, but not again within the hour.
    document.dispatchEvent(new Event('visibilitychange'));
    expect(checkForUpdate).toHaveBeenCalledTimes(1);
    vi.setSystemTime(Date.now() + 2 * hour);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(checkForUpdate).toHaveBeenCalledTimes(2);
  });

  it('keeps quiet when the check fails, e.g. offline', async () => {
    const updates = service();
    checkForUpdate.mockRejectedValueOnce(new Error('offline'));
    await vi.advanceTimersByTimeAsync(hour + hour / 4);
    expect(checkForUpdate).toHaveBeenCalled();
    expect(updates.ready()).toBe(false);
  });

  it('does nothing without a worker', async () => {
    const updates = service(false);
    await vi.advanceTimersByTimeAsync(3 * hour);
    expect(checkForUpdate).not.toHaveBeenCalled();
    expect(updates.ready()).toBe(false);
  });
});
