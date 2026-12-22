import { AuditItem } from '../core/api/models';
import { auditActionName, describeAudit } from './audit';

const item = (action: string, details: object, entityRef = '7'): AuditItem => ({
  id: 1,
  createdAtUtc: '2026-12-22T10:00:00Z',
  actorName: 'موظف الاستقبال',
  byPlatform: false,
  action,
  entityType: 'Student',
  entityRef,
  details: JSON.stringify(details),
});

describe('audit lines for WhatsApp reminders', () => {
  it('names the student and what was asked for', () => {
    const sent = item('payments.reminder_sent', {
      fullName: 'سارة محمود',
      remainingPiasters: 95000,
      months: ['2026-11', '2026-12'],
    });
    expect(auditActionName(sent.action)).toBe('تذكير بالدفع على واتساب');
    expect(describeAudit(sent)).toBe('سارة محمود، المستحق 950 ج.م');
  });

  it('says whether the centre wrote its own wording or went back to the default', () => {
    expect(auditActionName('settings.reminder_template_set')).toBe('تعديل رسالة التذكير بالدفع');
    expect(describeAudit(item('settings.reminder_template_set', { isDefault: false }, '1'))).toBe(
      'رسالة خاصة بالسنتر',
    );
    expect(describeAudit(item('settings.reminder_template_set', { isDefault: true }, '1'))).toBe(
      'الرجوع للرسالة الأصلية',
    );
  });
});
