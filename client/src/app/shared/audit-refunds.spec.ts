import { AuditItem } from '../core/api/models';
import { auditActionName, describeAudit } from './audit';

describe('audit line of a refund', () => {
  it('says how much, from which receipt and month, and why', () => {
    const item: AuditItem = {
      id: 1,
      createdAtUtc: '2026-12-26T10:00:00Z',
      actorName: 'المدير',
      byPlatform: false,
      action: 'payments.refunded',
      entityType: 'payment',
      entityRef: '17',
      details: JSON.stringify({ amountPiasters: 5000, month: '2026-12', reason: 'غاب أسبوعين' }),
    };
    expect(auditActionName(item.action)).toBe('رد مبلغ من دفعة');
    const line = describeAudit(item);
    for (const part of ['50\u00a0ج.م', 'إيصال رقم 17', 'ديسمبر 2026', 'غاب أسبوعين']) {
      expect(line).toContain(part);
    }
  });
});
