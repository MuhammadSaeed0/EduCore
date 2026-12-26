import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LimitState } from '../core/api/limits.api';
import { type } from '../testing/test-helpers';
import { LimitsEditorComponent } from './limits-editor';

describe('LimitsEditorComponent', () => {
  let http: HttpTestingController;

  const limits: LimitState[] = [
    { key: 'students', name: 'الطلاب', usage: 3, value: 5, isUnlimited: false, planValue: 150 },
    {
      key: 'teachers',
      name: 'المدرسون',
      usage: 7,
      value: null,
      isUnlimited: true,
      planValue: null,
    },
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(centreId: number | null): Promise<ComponentFixture<LimitsEditorComponent>> {
    const fixture = TestBed.createComponent(LimitsEditorComponent);
    if (centreId !== null) {
      fixture.componentRef.setInput('centreId', centreId);
    }
    fixture.detectChanges();
    http
      .expectOne(centreId === null ? '/api/limits' : `/api/platform/centres/${centreId}/limits`)
      .flush(limits);
    await fixture.whenStable();
    return fixture;
  }

  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const row = (fixture: ComponentFixture<unknown>, key: string) =>
    el(fixture).querySelector<HTMLElement>(`tr[data-key="${key}"]`)!;
  const number = (fixture: ComponentFixture<unknown>, key: string) =>
    row(fixture, key).querySelector<HTMLInputElement>('input[type=number]')!;
  const unlimited = (fixture: ComponentFixture<unknown>, key: string) =>
    row(fixture, key).querySelector<HTMLInputElement>('input[type=checkbox]')!;
  const saveButton = (fixture: ComponentFixture<unknown>) =>
    el(fixture).querySelector<HTMLButtonElement>('.save-row button')!;

  it('shows a centre its usage and limits, read-only', async () => {
    const fixture = await render(null);
    expect(row(fixture, 'students').textContent).toContain('3 / 5');
    expect(row(fixture, 'teachers').textContent).toContain('بلا حد');
    expect(el(fixture).querySelector('input')).toBeNull();
    expect(el(fixture).querySelector('.save-row')).toBeNull();
    expect(el(fixture).textContent).toContain('تحددها إدارة المنصة');
  });

  it('tells the platform what the plan sets by itself', async () => {
    const fixture = await render(4);
    expect(row(fixture, 'students').textContent).toContain('حد الخطة 150');
    expect(row(fixture, 'teachers').textContent).not.toContain('حد الخطة');
  });

  it('lets the platform change a limit and make another unlimited', async () => {
    const fixture = await render(4);
    expect(number(fixture, 'students').value).toBe('5');
    expect(number(fixture, 'teachers').disabled).toBe(true);
    expect(saveButton(fixture).disabled).toBe(true);

    type(number(fixture, 'students'), '200');
    unlimited(fixture, 'teachers').click();
    fixture.detectChanges();
    type(number(fixture, 'teachers'), '10');
    fixture.detectChanges();
    saveButton(fixture).click();

    const put = http.expectOne('/api/platform/centres/4/limits');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      limits: [
        { key: 'students', value: 200, isUnlimited: false },
        { key: 'teachers', value: 10, isUnlimited: false },
      ],
    });
    put.flush([
      { ...limits[0], value: 200 },
      { ...limits[1], value: 10, isUnlimited: false },
    ]);
    await fixture.whenStable();
    expect(el(fixture).textContent).toContain('تم حفظ الحدود');
    expect(row(fixture, 'teachers').textContent).toContain('7 / 10');
  });

  it('warns, without blocking, when a limit goes under what is used', async () => {
    const fixture = await render(4);
    type(number(fixture, 'students'), '2');
    fixture.detectChanges();
    expect(row(fixture, 'students').textContent).toContain('لن يُحذف شيء');
    expect(saveButton(fixture).disabled).toBe(false);
  });

  it('asks for a number before saving a limited value', async () => {
    const fixture = await render(4);
    type(number(fixture, 'students'), '');
    fixture.detectChanges();
    saveButton(fixture).click();
    fixture.detectChanges();
    expect(row(fixture, 'students').textContent).toContain('هذا الحقل مطلوب');
    http.expectNone('/api/platform/centres/4/limits');
  });
});
