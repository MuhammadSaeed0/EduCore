import { countOf } from './format';

describe('countOf', () => {
  it('gives a counted noun the form its number asks for', () => {
    expect([0, 1, 2, 3, 10, 11, 99, 100, 102, 103, 111].map((n) => countOf(n, 'charges'))).toEqual([
      '0 اشتراك',
      'اشتراك واحد',
      'اشتراكان',
      '3 اشتراكات',
      '10 اشتراكات',
      '11 اشتراكًا',
      '99 اشتراكًا',
      '100 اشتراك',
      '102 اشتراك',
      '103 اشتراكات',
      '111 اشتراكًا',
    ]);
  });

  it('follows the sentence around it', () => {
    expect(countOf(2, 'students')).toBe('طالبان');
    expect(countOf(2, 'ofStudents')).toBe('طالبين');
    expect(countOf(2, 'inGroups')).toBe('مجموعتين');
    expect(countOf(12, 'groups')).toBe('12 مجموعة');
  });
});
