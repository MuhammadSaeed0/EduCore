import { AuditItem } from '../core/api/models';
import { auditActionName, describeAudit } from './audit';

const item = (action: string, details: object): AuditItem => ({
  id: 1,
  createdAtUtc: '2026-12-22T10:00:00Z',
  actorName: 'موظف الاستقبال',
  byPlatform: false,
  action,
  entityType: 'student',
  entityRef: '7',
  details: JSON.stringify(details),
});

describe('audit lines for attendance cards', () => {
  it('names the student, the group and the day of a scan', () => {
    const scanned = item('students.attendance_scanned', {
      fullName: 'سارة محمود',
      group: 'رياضيات مساء',
      date: '2026-12-22',
    });
    expect(auditActionName(scanned.action)).toBe('حضور بالكارت');
    expect(describeAudit(scanned)).toContain('سارة محمود في رياضيات مساء');
  });

  it('describes a cancelled session and a make-up', () => {
    const details = { group: 'رياضيات مساء', date: '2026-12-22', makeUp: false, reason: 'إجازة' };
    const cancelled = item('students.session_cancelled', details);
    expect(auditActionName(cancelled.action)).toBe('إلغاء حصة');
    expect(describeAudit(cancelled)).toBe('رياضيات مساء، حصة ملغية يوم 22/12/2026: إجازة');
    const makeUp = item('students.session_make_up_added', {
      ...details,
      makeUp: true,
      startTime: '17:00:00',
      endTime: '18:30:00',
      reason: null,
    });
    expect(describeAudit(makeUp)).toBe(
      'رياضيات مساء، حصة تعويضية يوم 22/12/2026 من 5:00\u00a0م إلى 6:30\u00a0م',
    );
  });
});
