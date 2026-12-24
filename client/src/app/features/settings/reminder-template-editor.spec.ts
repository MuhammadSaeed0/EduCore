import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ReminderTemplate } from '../../core/api/reminders.api';
import { useCentre } from '../../testing/centre';
import { ReminderTemplateEditorComponent, renderReminder } from './reminder-template-editor';

const defaultTemplate =
  'السلام عليكم {ولي_الأمر}\nعلى {اسم_الطالب} مبلغ {المبلغ}\n{اسم_السنتر} - {تليفون_السنتر}';
const placeholders = [
  '{اسم_الطالب}',
  '{ولي_الأمر}',
  '{المبلغ}',
  '{الشهور}',
  '{اسم_السنتر}',
  '{تليفون_السنتر}',
];
const atDefault: ReminderTemplate = {
  template: defaultTemplate,
  isDefault: true,
  defaultTemplate,
  placeholders,
  reviewed: true,
};

describe('ReminderTemplateEditorComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(start: ReminderTemplate = atDefault) {
    const fixture = TestBed.createComponent(ReminderTemplateEditorComponent);
    fixture.detectChanges();
    http.expectOne('/api/reminders/template').flush(start);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const box = el.querySelector<HTMLTextAreaElement>('#reminder-template')!;
    const button = (label: string) =>
      Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find(
        (b) => b.textContent!.trim() === label,
      );
    const type = async (value: string) => {
      box.value = value;
      box.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      await fixture.whenStable();
    };
    return { fixture, el, box, button, type };
  }

  it('fills placeholders like the server and tidies lines left with a separator', () => {
    expect(
      renderReminder('السلام عليكم {ولي_الأمر}،\n{اسم_السنتر} - {تليفون_السنتر}', {
        '{ولي_الأمر}': '',
        '{اسم_السنتر}': 'سنتر تجربة',
        '{تليفون_السنتر}': '',
      }),
    ).toBe('السلام عليكم\nسنتر تجربة');
  });

  it('shows the wording with a live preview, and saves only a change', async () => {
    const { fixture, el, box, button, type } = await render();
    expect(box.value).toBe(defaultTemplate);
    expect(el.querySelector('.reminder-preview')!.textContent).toContain(
      'على أحمد محمود مبلغ 600 ج.م',
    );
    expect(button('حفظ الرسالة')!.disabled).toBe(true);
    expect(button('الرجوع للرسالة الأصلية')).toBeUndefined();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);

    await type('أهلًا {ولي_الأمر}');
    expect(el.querySelector('.reminder-preview')!.textContent).toBe('أهلًا محمود السيد');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
    button('حفظ الرسالة')!.click();
    const save = http.expectOne('/api/reminders/template');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ template: 'أهلًا {ولي_الأمر}' });
    save.flush({ ...atDefault, template: 'أهلًا {ولي_الأمر}', isDefault: false });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(el.querySelector('[role=status]')!.textContent).toContain('تم حفظ رسالة التذكير');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);

    // Back to the default: blank is sent, the server answers with the default wording.
    button('الرجوع للرسالة الأصلية')!.click();
    const reset = http.expectOne('/api/reminders/template');
    expect(reset.request.body).toEqual({ template: '' });
    reset.flush(atDefault);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(box.value).toBe(defaultTemplate);
  });

  it('puts a placeholder where the cursor is', async () => {
    const { el, box, type } = await render();
    await type('على  مبلغ');
    box.setSelectionRange(4, 4);
    Array.from(el.querySelectorAll<HTMLButtonElement>('.placeholders button'))
      .find((b) => b.textContent!.trim() === 'اسم الطالب')!
      .click();
    expect(box.value).toBe('على {اسم_الطالب} مبلغ');
  });

  it('shows the server refusing a wording that is too long', async () => {
    const { fixture, el, button, type } = await render();
    await type('x');
    button('حفظ الرسالة')!.click();
    http
      .expectOne('/api/reminders/template')
      .flush({ errors: { template: ['too_long'] } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(el.textContent).toContain('النص أطول من المسموح.');
  });
  it('lets a manager approve the default wording once, unchanged', async () => {
    const { fixture, el, button } = await render({ ...atDefault, reviewed: false });
    expect(el.textContent).toContain('اضغط حفظ لاعتمادها');
    expect(button('حفظ الرسالة')!.disabled).toBe(false);

    button('حفظ الرسالة')!.click();
    const save = http.expectOne('/api/reminders/template');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ template: defaultTemplate });
    save.flush(atDefault);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(el.textContent).not.toContain('اضغط حفظ لاعتمادها');
    expect(button('حفظ الرسالة')!.disabled).toBe(true);
  });
});
