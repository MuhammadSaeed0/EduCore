const ones = ['', 'واحد', 'اثنان', 'ثلاثة', 'أربعة', 'خمسة', 'ستة', 'سبعة', 'ثمانية', 'تسعة'];
const tens = ['', '', 'عشرون', 'ثلاثون', 'أربعون', 'خمسون', 'ستون', 'سبعون', 'ثمانون', 'تسعون'];
const hundreds = [
  '',
  'مائة',
  'مائتان',
  'ثلاثمائة',
  'أربعمائة',
  'خمسمائة',
  'ستمائة',
  'سبعمائة',
  'ثمانمائة',
  'تسعمائة',
];

/** Forms of a counted noun: alone (1), dual (2), plural (3–10), accusative singular (11–99). */
interface Noun {
  one: string;
  two: string;
  plural: string;
  accusative: string;
}

const thousand: Noun = { one: 'ألف', two: 'ألفان', plural: 'آلاف', accusative: 'ألفًا' };
const million: Noun = { one: 'مليون', two: 'مليونان', plural: 'ملايين', accusative: 'مليونًا' };
const pound: Noun = { one: 'جنيه', two: 'جنيهان', plural: 'جنيهات', accusative: 'جنيهًا' };
const piaster: Noun = { one: 'قرش', two: 'قرشان', plural: 'قروش', accusative: 'قرشًا' };

function below100(n: number): string {
  if (n < 10) {
    return ones[n];
  }
  if (n === 10) {
    return 'عشرة';
  }
  if (n === 11) {
    return 'أحد عشر';
  }
  if (n === 12) {
    return 'اثنا عشر';
  }
  if (n < 20) {
    return `${ones[n - 10]} عشر`;
  }
  const unit = n % 10;
  const ten = tens[Math.floor(n / 10)];
  return unit ? `${ones[unit]} و${ten}` : ten;
}

function below1000(n: number): string {
  return [hundreds[Math.floor(n / 100)], below100(n % 100)].filter(Boolean).join(' و');
}

/**
 * "count noun" with Arabic agreement. A count of 1 or 2 is said by the noun alone; the noun's
 * form follows the last two digits. Directly before another noun (`beforeNoun`) the 11–99 form
 * loses its tanween ("أحد عشر ألف جنيه").
 */
function counted(count: number, noun: Noun, beforeNoun = false): string {
  if (count === 1) {
    return noun.one;
  }
  if (count === 2) {
    return noun.two;
  }
  const rest = count % 100;
  const form =
    rest >= 3 && rest <= 10 ? noun.plural : rest >= 11 && !beforeNoun ? noun.accusative : noun.one;
  return `${words(count)} ${form}`;
}

/** Whole number (0 to 999,999,999) in Arabic words, masculine. */
export function words(n: number, beforeNoun = false): string {
  if (n === 0) {
    return 'صفر';
  }
  const millions = Math.floor(n / 1_000_000);
  const thousands = Math.floor((n % 1_000_000) / 1000);
  const rest = n % 1000;
  return [
    millions ? counted(millions, million, beforeNoun && !thousands && !rest) : '',
    thousands ? counted(thousands, thousand, beforeNoun && !rest) : '',
    rest ? below1000(rest) : '',
  ]
    .filter(Boolean)
    .join(' و');
}

function money(count: number, noun: Noun): string {
  if (count === 1) {
    return `${noun.one} واحد`;
  }
  if (count === 2) {
    return noun.two;
  }
  const rest = count % 100;
  const form = rest >= 3 && rest <= 10 ? noun.plural : rest >= 11 ? noun.accusative : noun.one;
  return `${words(count, true)} ${form}`;
}

/** An amount in Egyptian pounds as written on receipts: "فقط مائتان وخمسون جنيهًا لا غير". */
export function amountInWords(piasters: number): string {
  const value = Math.max(0, Math.round(piasters));
  const pounds = Math.floor(value / 100);
  const rest = value % 100;
  const parts = [pounds ? money(pounds, pound) : '', rest ? money(rest, piaster) : ''].filter(
    Boolean,
  );
  return `فقط ${parts.length ? parts.join(' و') : `صفر ${pound.one}`} لا غير`;
}
