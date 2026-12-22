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

  it('notes that a renewed card replaces the old one', () => {
    const renewed = item('students.card_renewed', { fullName: 'سارة محمود' });
    expect(auditActionName(renewed.action)).toBe('كارت حضور جديد');
    expect(describeAudit(renewed)).toBe('سارة محمود، والكارت القديم لم يعد يعمل');
  });
});
