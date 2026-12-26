import { MarkupToken, parseMarkup } from './parse-markup';

const text = (value: string): MarkupToken => ({ type: 'text', text: value });
const code = (value: string): MarkupToken => ({ type: 'code', text: value });

describe('parseMarkup', () => {
  it('does not need URL.parse (missing in Safari 17)', () => {
    const parse = Object.getOwnPropertyDescriptor(URL, 'parse');
    Reflect.deleteProperty(URL, 'parse');
    try {
      expect(parseMarkup('U(https://example.com/a)')).toEqual([
        { type: 'link', text: 'https://example.com/a', href: 'https://example.com/a' },
      ]);
      expect(parseMarkup('U(no address)')).toEqual([{ type: 'text', text: 'U(no address)' }]);
    } finally {
      if (parse) {
        Object.defineProperty(URL, 'parse', parse);
      }
    }
  });

  it.each(['O', 'V', 'C', 'M', 'E', 'RV'])('%s() is code', (marker) => {
    expect(parseMarkup(`see ${marker}(some.value) here`)).toEqual([
      text('see '),
      code('some.value'),
      text(' here'),
    ]);
  });

  it('O(name=value) and RV(ignore:x) keep their text', () => {
    expect(parseMarkup('O(state=absent)')).toEqual([code('state=absent')]);
    expect(parseMarkup('RV(ignore:backup_file)')).toEqual([code('ignore:backup_file')]);
  });

  it('I() is italic, B() is bold', () => {
    expect(parseMarkup('I(dnf)B(not)')).toEqual([
      { type: 'italic', text: 'dnf' },
      { type: 'bold', text: 'not' },
    ]);
  });

  it('markers next to punctuation: E(A)/E(B), (V(x))', () => {
    expect(parseMarkup('E(GIT_SSH)/E(GIT_SSH_COMMAND)')).toEqual([
      code('GIT_SSH'),
      text('/'),
      code('GIT_SSH_COMMAND'),
    ]);
    expect(parseMarkup('(V(x))')).toEqual([text('('), code('x'), text(')')]);
  });

  it('a backslash escapes ) in the semantic markers only', () => {
    expect(parseMarkup(String.raw`V(a\)b\\c)`)).toEqual([code(String.raw`a)b\c`)]);
    expect(parseMarkup(String.raw`C(a\)b`)).toEqual([code('a\\'), text('b')]);
  });

  it.each([
    'TMP(S)',
    'HTTP(S)',
    'xV(1)',
    '1V(1)',
    '_V(1)',
    'éV(1)',
    'url(bzr+,hg+)',
    'R(handling complex validation,complex_configuration_validation)',
    'X(unknown)',
    'V()',
    'V(not closed',
    'V',
    '',
  ])('%j is plain text', (source) => {
    expect(parseMarkup(source)).toEqual(source ? [text(source)] : []);
  });

  it('U() and L() are links for http and https', () => {
    expect(parseMarkup('U(https://docs.python.org/3/library/re.html).')).toEqual([
      {
        type: 'link',
        text: 'https://docs.python.org/3/library/re.html',
        href: 'https://docs.python.org/3/library/re.html',
      },
      text('.'),
    ]);
    expect(parseMarkup('L(Cipher List, the format, HTTP://example.com/a#B)')).toEqual([
      { type: 'link', text: 'Cipher List, the format', href: 'http://example.com/a#B' },
    ]);
  });

  it.each([
    'U(javascript:alert)',
    'L(click,javascript:alert(1))',
    'L(click, JaVaScRiPt:alert(1))',
    'L(click,java\nscript:alert(1))',
    'L(click,\u0001javascript:alert(1))',
    'L(click,data:text/html;base64,PHNjcmlwdD4=)',
    'L(click,vbscript:x)',
    'L(click,file:///etc/passwd)',
    'L(click,//evil.example/x)',
    'L(click,/relative)',
    'L(click,https:)',
    'L(no comma)',
    'L(,https://example.com)',
  ])('%j is no link', (source) => {
    expect(parseMarkup(source)).toEqual([text(source)]);
  });

  it('a dropped link keeps the markers around it', () => {
    expect(parseMarkup('V(a) L(x,javascript:y) V(b)')).toEqual([
      code('a'),
      text(' L(x,javascript:y) '),
      code('b'),
    ]);
  });
});
