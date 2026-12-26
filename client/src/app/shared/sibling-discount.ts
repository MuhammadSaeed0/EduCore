import { SiblingDiscountRule } from '../core/api/models';
import { formatPercent } from '../core/api/payroll.api';
import { formatMoney } from './format';

/** What the rule takes off one charge: "10% من الاشتراك"; empty without a rule. */
export function siblingDiscountValue(rule: Partial<SiblingDiscountRule>): string {
  switch (rule.kind) {
    case 'Percentage':
      return `${formatPercent(rule.percentBasisPoints ?? 0)} من الاشتراك`;
    case 'Fixed':
      return `${formatMoney(rule.amountPiasters ?? 0)} من الاشتراك`;
    default:
      return '';
  }
}
