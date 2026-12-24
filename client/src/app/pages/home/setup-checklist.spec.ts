import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SetupState } from '../../core/api/setup.api';
import { SetupChecklistComponent } from './setup-checklist';

const newCentre: SetupState = {
  steps: [
    { key: 'grades', done: true },
    { key: 'subjects', done: true },
    { key: 'teacher', done: false },
    { key: 'group', done: false },
    { key: 'enrollment', done: false },
    { key: 'branding', done: false },
    { key: 'reminder', done: false },
  ],
  canHide: false,
  hidden: false,
};

const basicsDone: SetupState = {
  ...newCentre,
  steps: newCentre.steps.map((s) => ({ ...s, done: s.key !== 'branding' && s.key !== 'reminder' })),
  canHide: true,
};

describe('SetupChecklistComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(state: SetupState) {
    const fixture = TestBed.createComponent(SetupChecklistComponent);
    fixture.detectChanges();
    http.expectOne('/api/setup').flush(state);
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const items = () =>
      Array.from(el.querySelectorAll('.setup-steps li')).map((li) => ({
        done: li.classList.contains('done'),
        title: li.querySelector('a')!.textContent!.trim(),
        href: li.querySelector('a')!.getAttribute('href'),
        state: li.querySelector('.visually-hidden')!.textContent!.trim(),
      }));
    const hideButton = () =>
      Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === 'إخفاء');
    return { fixture, el, items, hideButton };
  }

  it('lists every step with its state and a link to where it is done', async () => {
    const { el, items, hideButton } = await render(newCentre);

    expect(el.querySelector('h2')!.textContent!.trim()).toBe('ابدأ تجهيز السنتر');
    expect(el.textContent).toContain('2 من 7 خطوات جاهزة.');
    expect(items()).toEqual([
      { done: true, title: 'الصفوف الدراسية', href: '/settings?tab=catalog', state: '، تمت' },
      { done: true, title: 'المواد', href: '/settings?tab=catalog', state: '، تمت' },
      { done: false, title: 'مدرس واحد على الأقل', href: '/teachers', state: '، لم تتم' },
      { done: false, title: 'مجموعة بمواعيدها', href: '/groups/new', state: '، لم تتم' },
      { done: false, title: 'طالب مسجّل في مجموعة', href: '/students/new', state: '، لم تتم' },
      {
        done: false,
        title: 'شعار السنتر أو لونه',
        href: '/settings?tab=branding',
        state: '، لم تتم',
      },
      {
        done: false,
        title: 'رسالة تذكير واتساب',
        href: '/settings?tab=reminders',
        state: '، لم تتم',
      },
    ]);
    // Done steps are ticked; the rest show their number.
    const marks = Array.from(el.querySelectorAll('.setup-mark'));
    expect(marks[0].querySelector('app-icon')).not.toBeNull();
    expect(marks[2].textContent!.trim()).toBe('3');
    // The basics are missing, so it cannot be hidden yet.
    expect(hideButton()).toBeUndefined();
  });

  it('shows only the steps the server sends (a disabled feature has none)', async () => {
    const { items } = await render({
      ...newCentre,
      steps: newCentre.steps.filter((s) => s.key !== 'reminder'),
    });
    expect(items().map((i) => i.title)).not.toContain('رسالة تذكير واتساب');
    expect(items().length).toBe(6);
  });

  it('is not shown once every step is done, nor after a manager hid it', async () => {
    const complete = await render({
      ...newCentre,
      steps: newCentre.steps.map((s) => ({ ...s, done: true })),
      canHide: true,
    });
    expect(complete.el.querySelector('.setup-checklist')).toBeNull();

    const hidden = await render({ ...basicsDone, hidden: true });
    expect(hidden.el.querySelector('.setup-checklist')).toBeNull();
  });

  it('hides for the centre on the server once the basics exist', async () => {
    const { fixture, el, hideButton } = await render(basicsDone);

    hideButton()!.click();
    const request = http.expectOne('/api/setup/hide');
    expect(request.request.method).toBe('POST');
    request.flush({ ...basicsDone, hidden: true });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('.setup-checklist')).toBeNull();
  });

  it('keeps the checklist and says why when hiding fails', async () => {
    const { fixture, el, hideButton } = await render(basicsDone);

    hideButton()!.click();
    http
      .expectOne('/api/setup/hide')
      .flush({ errors: { steps: ['not_ready'] } }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('.setup-checklist')).not.toBeNull();
    expect(el.querySelector('[role=alert]')!.textContent).toContain('أكمل الصفوف والمواد');
    expect(hideButton()!.disabled).toBe(false);
  });

  it('stays out of the way when the state cannot be read', async () => {
    const fixture = TestBed.createComponent(SetupChecklistComponent);
    fixture.detectChanges();
    http.expectOne('/api/setup').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('.setup-checklist')).toBeNull();
  });
});
