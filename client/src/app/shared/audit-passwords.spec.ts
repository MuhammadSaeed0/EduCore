import { AuditItem } from '../core/api/models';
import { auditActionName, describeAudit } from './audit';

const item = (action: string): AuditItem => ({
  id: 1,
  createdAtUtc: '2026-12-26T10:00:00Z',
  actorName: 'مالك المنصة',
  byPlatform: true,
  action,
  entityType: 'user',
  entityRef: '7',
  details: JSON.stringify({ fullName: 'أحمد علي' }),
});

describe('audit lines for password resets', () => {
  it.each([
    ['settings.staff_password_set', 'إعادة تعيين كلمة مرور حساب'],
    ['settings.teacher_account_password_set', 'إعادة تعيين كلمة مرور مدرس'],
    ['platform.manager_password_set', 'إعادة تعيين كلمة مرور مدير'],
    ['platform.account_password_set', 'إعادة تعيين كلمة مرور حساب منصة'],
  ])('names %s and whose password it was', (action, name) => {
    expect(auditActionName(action)).toBe(name);
    expect(describeAudit(item(action))).toBe('أحمد علي');
  });
});
