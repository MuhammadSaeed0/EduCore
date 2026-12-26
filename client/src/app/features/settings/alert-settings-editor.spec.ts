import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { useCentre } from '../../testing/centre';
import { choose } from '../../testing/test-helpers';
import { AlertSettingsEditorComponent } from './alert-settings-editor';

describe('AlertSettingsEditorComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(features?: string[]) {
    useCentre(features);
    const fixture = TestBed.createComponent(AlertSettingsEditorComponent);
    fixture.detectChanges();
    http.expectOne('/api/alerts/settings').flush({ absencesInARow: 3, dueAfterDay: 10 });
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const save = () => el.querySelector<HTMLButtonElement>('button[type=submit]')!;
    return { fixture, el, save };
  }

  it('shows the settings in use, with nothing to save', async () => {
    const { fixture, el, save } = await render();
    expect(el.querySelector<HTMLSelectElement>('#alert-absences')!.value).toBe('3');
    expect(el.querySelector<HTMLSelectElement>('#alert-day')!.value).toBe('10');
    expect(save().disabled).toBe(true);
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
  });

  it('saves both', async () => {
    const { fixture, el, save } = await render();
    choose(el.querySelector<HTMLSelectElement>('#alert-absences')!, '2');
    choose(el.querySelector<HTMLSelectElement>('#alert-day')!, '15');
    await fixture.whenStable();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
    save().click();
    const request = http.expectOne('/api/alerts/settings');
    expect([request.request.method, request.request.body]).toEqual([
      'PUT',
      { absencesInARow: 2, dueAfterDay: 15 },
    ]);
    request.flush({ absencesInARow: 2, dueAfterDay: 15 });
    await fixture.whenStable();
    expect(el.querySelector('[role=status]')!.textContent).toContain('تم حفظ إعدادات التنبيهات');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
  });

  it('keeps the choice and says why when saving fails', async () => {
    const { fixture, el, save } = await render();
    choose(el.querySelector<HTMLSelectElement>('#alert-day')!, '15');
    await fixture.whenStable();
    save().click();
    http.expectOne('/api/alerts/settings').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(el.querySelector('[role=alert]')).not.toBeNull();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
  });

  it('asks only about what the centre uses', async () => {
    const { el } = await render(['attendance']);
    expect(el.querySelector('#alert-absences')).not.toBeNull();
    expect(el.querySelector('#alert-day')).toBeNull();
  });
});
