import { AuditItem } from '../core/api/models';
import { auditActionName, describeAudit } from './audit';

const item = (action: string, details: object | null, entityRef: string | null): AuditItem => ({
  id: 1,
  createdAtUtc: '2026-12-26T10:00:00Z',
  actorName: 'مالك المنصة',
  byPlatform: true,
  action,
  entityType: 'offline_code',
  entityRef,
  details: details && JSON.stringify(details),
});

describe('audit lines for the offline copy', () => {
  it('names the customer, the count or the file', () => {
    const made = item('platform.offline_code_made', { name: 'سنتر النور', device: null }, '7');
    expect(auditActionName(made.action)).toBe('عمل كود تفعيل للنسخة الأوفلاين');
    expect(describeAudit(made)).toBe('سنتر النور');
    expect(describeAudit(item('platform.offline_codes_imported', { count: 12 }, null))).toBe(
      '12 كودًا',
    );
    expect(describeAudit(item('platform.offline_package_set', { size: 9 }, 'copy.zip'))).toBe(
      'copy.zip',
    );
    expect(describeAudit(item('platform.offline_key_set', null, null))).toBe(
      'حفظ مفتاح أكواد النسخة الأوفلاين',
    );
  });
});
