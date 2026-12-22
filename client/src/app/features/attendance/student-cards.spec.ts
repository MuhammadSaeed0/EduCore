import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { StudentCard } from '../../core/api/models';
import { signInAs } from '../../testing/test-helpers';
import { StudentCardsPage } from './student-cards.page';

const saraMaths: StudentCard = {
  studentId: 7,
  fullName: 'سارة محمود',
  gradeName: 'الصف الأول الثانوي',
  groupId: 5,
  groupName: 'رياضيات مساء',
  subjectName: 'رياضيات',
  code: '15-3',
};
const saraPhysics: StudentCard = {
  ...saraMaths,
  groupId: 6,
  groupName: 'فيزياء عصر',
  subjectName: 'فيزياء',
  code: '15-4',
};
const omarMaths: StudentCard = {
  ...saraMaths,
  studentId: 8,
  fullName: 'عمر خالد',
  gradeName: null,
  code: '16-3',
};

describe('attendance cards', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'students/:id/cards', component: StudentCardsPage, data: { cards: 'student' } },
          { path: 'groups/:id/cards', component: StudentCardsPage, data: { cards: 'group' } },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(url: string, api: string, body: StudentCard[]) {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create(url);
    const request = http.expectOne(api);
    expect(request.request.method).toBe('GET');
    request.flush(body);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text);
  const texts = (el: HTMLElement, selector: string) =>
    Array.from(el.querySelectorAll(selector), (e) => e.textContent!.trim());

  it('shows one card for each of the student’s groups, with its own code', async () => {
    const { el } = await open('/students/7/cards', '/api/students/7/cards', [
      saraMaths,
      saraPhysics,
    ]);
    expect(el.querySelectorAll('.student-card').length).toBe(2);
    expect(texts(el, '.student-card-group')).toEqual([
      'رياضيات · رياضيات مساء',
      'فيزياء · فيزياء عصر',
    ]);
    expect(texts(el, '.student-card-code')).toEqual(['15-3', '15-4']);
    expect(texts(el, '.student-card-name')).toEqual(['سارة محمود', 'سارة محمود']);
    expect(el.querySelector('.student-card svg')!.getAttribute('aria-label')).toBe(
      'كود حضور سارة محمود في رياضيات مساء',
    );
    expect(el.querySelector('a[href="/students/7"]')).not.toBeNull();
    expect(button(el, 'طباعة')).toBeDefined();
    expect(el.textContent).toContain('2 كارت');
  });

  it('says when the student is in no group', async () => {
    const { el } = await open('/students/7/cards', '/api/students/7/cards', []);
    expect(el.querySelector('.status')!.textContent).toContain('غير مسجل في أي مجموعة');
    expect(button(el, 'طباعة')).toBeUndefined();
  });

  it('prints every card of a group together', async () => {
    const { el } = await open('/groups/5/cards', '/api/groups/5/cards', [saraMaths, omarMaths]);
    expect(el.querySelector('h1')!.textContent).toBe('كروت الحضور');
    expect(texts(el, '.student-card-code')).toEqual(['15-3', '16-3']);
    expect(el.querySelectorAll('.student-card-grade').length).toBe(1);
    expect(el.querySelector('a[href="/groups/5"]')).not.toBeNull();
  });

  it('says when the group has no students', async () => {
    const { el } = await open('/groups/5/cards', '/api/groups/5/cards', []);
    expect(el.querySelector('.status')!.textContent).toContain('لا يوجد طلاب');
  });
});
