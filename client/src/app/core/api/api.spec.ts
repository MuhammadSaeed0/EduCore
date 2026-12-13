import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CatalogApi } from './catalog.api';
import { GroupsApi } from './groups.api';
import { TeachersApi } from './teachers.api';

describe('API services', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists grades and subjects, with archived ones only on request', () => {
    const catalog = TestBed.inject(CatalogApi);
    catalog.grades().subscribe();
    catalog.subjects(true).subscribe();

    expect(http.expectOne('/api/grades').request.params.keys()).toEqual([]);
    expect(http.expectOne('/api/subjects?includeArchived=true').request.method).toBe('GET');
  });

  it('archives and restores through dedicated endpoints', () => {
    TestBed.inject(CatalogApi).setGradeActive(3, false).subscribe();
    TestBed.inject(CatalogApi).setSubjectActive(4, true).subscribe();
    TestBed.inject(TeachersApi).setActive(5, false).subscribe();
    TestBed.inject(GroupsApi).setActive(6, true).subscribe();

    for (const url of [
      '/api/grades/3/archive',
      '/api/subjects/4/restore',
      '/api/teachers/5/archive',
      '/api/groups/6/restore',
    ]) {
      expect(http.expectOne(url).request.method).toBe('POST');
    }
  });

  it('sends only the group filters that are set', () => {
    TestBed.inject(GroupsApi)
      .list({ subjectId: 2, gradeId: null, teacherId: 7, includeArchived: true })
      .subscribe();
    const req = http.expectOne((r) => r.url === '/api/groups');
    expect(req.request.params.get('subjectId')).toBe('2');
    expect(req.request.params.has('gradeId')).toBe(false);
    expect(req.request.params.get('teacherId')).toBe('7');
    expect(req.request.params.get('includeArchived')).toBe('true');
  });

  it('creates and updates teachers and groups with the given body', () => {
    const teacher = { fullName: 'T', phone: null, notes: null };
    TestBed.inject(TeachersApi).create(teacher).subscribe();
    TestBed.inject(TeachersApi).update(9, teacher).subscribe();
    const group = {
      name: 'G',
      subjectId: 1,
      gradeId: 1,
      teacherId: 1,
      monthlyFeePiasters: 100,
      schedules: [],
    };
    TestBed.inject(GroupsApi).update(8, group).subscribe();

    const created = http.expectOne((r) => r.url === '/api/teachers' && r.method === 'POST');
    expect(created.request.body).toEqual(teacher);
    expect(http.expectOne('/api/teachers/9').request.method).toBe('PUT');
    expect(http.expectOne('/api/groups/8').request.body).toEqual(group);
  });

  it('lists a group’s enrollments, including ended ones on request', () => {
    TestBed.inject(GroupsApi).enrollments(4, true).subscribe();
    expect(http.expectOne('/api/groups/4/enrollments?includeEnded=true').request.method).toBe(
      'GET',
    );
  });
});
