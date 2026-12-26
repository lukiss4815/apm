import { TestBed } from '@angular/core/testing';
import { AnsibleMarkup } from './ansible-markup';

describe('AnsibleMarkup', () => {
  function render(text: string): HTMLElement {
    const fixture = TestBed.createComponent(AnsibleMarkup);
    fixture.componentRef.setInput('text', text);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('renders the markers without extra white space', () => {
    const el = render('Set O(state=absent), V(yes) or I(dnf)B(!), not TMP(S).');
    expect(el.textContent).toBe('Set state=absent, yes or dnf!, not TMP(S).');
    expect([...el.querySelectorAll('code')].map((c) => c.textContent)).toEqual([
      'state=absent',
      'yes',
    ]);
    expect(el.querySelector('em')?.textContent).toBe('dnf');
    expect(el.querySelector('strong')?.textContent).toBe('!');
  });

  it('opens links in a new tab without access to this window', () => {
    const link = render('L(gssapi,https://example.com/a)').querySelector('a');
    expect(link?.getAttribute('href')).toBe('https://example.com/a');
    expect(link?.getAttribute('rel')).toBe('noopener');
    expect(link?.getAttribute('target')).toBe('_blank');
    expect(link?.textContent).toBe('gssapi');
  });

  it.each([
    '<img src=x onerror=alert(1)>',
    'V(<img src=x onerror=alert(1)>)',
    'I(<script>alert(1)</script>)',
    'L(<img src=x>,https://example.com/)',
    '&lt;b&gt; <b>bold</b>',
  ])('shows HTML as text: %s', (source) => {
    const el = render(source);
    expect(el.querySelector('img, script, b')).toBeNull();
    expect(el.textContent).toContain('<');
    if (!/^[A-Z]\(/.test(source)) {
      expect(el.textContent).toBe(source);
    }
  });

  it('drops javascript: links and keeps their source as text', () => {
    const el = render('L(click,javascript:alert(1))');
    expect(el.querySelector('a')).toBeNull();
    expect(el.textContent).toBe('L(click,javascript:alert(1))');
  });
});
