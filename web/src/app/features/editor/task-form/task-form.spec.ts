import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { MatSelectHarness } from '@angular/material/select/testing';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { ModuleDefinition } from '../../../api/generated/models/module-definition';
import { PlaybookTask } from '../../../api/generated/models/playbook-task';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { buildTaskForm, TaskForm } from '../editor-form';
import { ModuleDefinitions } from '../module-definitions';
import { MODULES, moduleFixture, syntheticModule } from '../testing/module-fixtures';
import { TaskFormPanel } from './task-form';

const API = 'http://localhost:5080/api/v1/modules/';

describe('TaskFormPanel', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<TaskFormPanel>;
  let el: HTMLElement;
  let task: TaskForm;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        ModuleDefinitions,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  const settle = () => fixture.whenStable();
  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const all = (id: string) => [...el.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`)];
  const option = (name: string) =>
    el.querySelector<HTMLElement>(`[data-option="${name}"]`) as HTMLElement;
  const inOption = <T extends HTMLElement>(name: string, id: string) =>
    option(name).querySelector<T>(`[data-testid="${id}"]`);
  const names = () => all('option').map((o) => o.dataset['option']);
  const params = () => task.controls.params.toParams();

  async function show(fqcn: string, stored: Partial<PlaybookTask> = {}, gatherFacts = true) {
    task = buildTaskForm({ moduleFqcn: fqcn, name: 'Task', ...stored });
    fixture = TestBed.createComponent(TaskFormPanel);
    fixture.componentRef.setInput('task', task);
    fixture.componentRef.setInput('gatherFacts', gatherFacts);
    el = fixture.nativeElement as HTMLElement;
    await settle();
  }

  async function open(module: ModuleDefinition, stored: Partial<PlaybookTask> = {}, facts = true) {
    await show(module.fqcn, stored, facts);
    backend.expectOne(API + module.fqcn).flush(module);
    await settle();
  }

  async function openAdvanced() {
    const details = byId<HTMLDetailsElement>('advanced') as HTMLDetailsElement;
    details.open = true;
    details.dispatchEvent(new Event('toggle'));
    await settle();
  }

  async function type(input: HTMLInputElement | null, value: string) {
    (input as HTMLInputElement).value = value;
    input?.dispatchEvent(new Event('input'));
    await settle();
  }

  const select = (testId: string, name?: string) =>
    TestbedHarnessEnvironment.loader(fixture).getHarness(
      MatSelectHarness.with({
        selector: `[data-testid="${testId}"]`,
        ...(name ? { ancestor: `[data-option="${name}"]` } : {}),
      }),
    );

  // Up to 30 Material fields each: more than the default 5 s on a busy machine.
  it.each(Object.keys(MODULES))('renders every option of %s', { timeout: 20_000 }, async (fqcn) => {
    const module = MODULES[fqcn];
    await open(module);
    expect(names()).toEqual(module.basicOptions);
    if (byId('advanced')) {
      await openAdvanced();
    }
    expect(names().slice().sort()).toEqual(Object.keys(module.options).sort());
    expect(all('option-unsupported')).toHaveLength(0);
    // Each option has exactly one way to enter a value.
    for (const element of all('option')) {
      expect(element.querySelectorAll('mat-select, input, textarea')).toHaveLength(1);
    }
    expect(params()).toEqual({});
  });

  it('file.state: options in the order of choices, not of choiceDescriptions', async () => {
    const file = moduleFixture('file');
    const order = ['absent', 'directory', 'file', 'hard', 'link', 'touch'];
    // The recorded jsonb order differs, so the wrong source would be noticed.
    expect(Object.keys(file.options['state'].choiceDescriptions ?? {})).not.toEqual(order);

    await open(file);
    const field = await select('option-select', 'state');
    await field.open();
    const texts = await Promise.all((await field.getOptions()).map((o) => o.getText()));
    expect(texts).toEqual(['Not set', ...order]);
    expect([...option('state').querySelectorAll('dt')].map((e) => e.textContent?.trim())).toEqual(
      order,
    );
    expect(inOption('state', 'choice-description')?.textContent).toContain('recursively deleted');
  });

  it('bool: not set, yes, no', async () => {
    await open(moduleFixture('service'), { params: { name: 'a', enabled: false } });
    const field = await select('option-select', 'enabled');
    expect(await field.getValueText()).toBe('no');
    await field.clickOptions({ text: 'yes' });
    expect(params()).toEqual({ name: 'a', enabled: true });
    await field.clickOptions({ text: 'Not set' });
    expect(params()).toEqual({ name: 'a' });
    expect(await field.getValueText()).toBe('Not set');
  });

  it('a required bool is a toggle, a required choice has no "Not set"', async () => {
    await open(
      syntheticModule({
        flag: { type: 'bool', required: true },
        pick: { type: 'str', required: true, choices: ['b', 'a'] },
      }),
    );
    option('flag').querySelector<HTMLButtonElement>('button[role="switch"]')?.click();
    await settle();
    const field = await select('option-select', 'pick');
    await field.open();
    expect(await Promise.all((await field.getOptions()).map((o) => o.getText()))).toEqual([
      'b',
      'a',
    ]);
    await field.clickOptions({ text: 'a' });
    expect(params()).toEqual({ flag: true, pick: 'a' });
  });

  it('int: letters are an error on the field at once, never a silent omission', async () => {
    await open(moduleFixture('wait_for'));
    const input = inOption<HTMLInputElement>('port', 'option-input') as HTMLInputElement;
    expect(input.type).toBe('text');
    expect(input.inputMode).toBe('numeric');
    await type(input, 'abc');
    expect(inOption('port', 'option-error')?.textContent).toBe('Enter a whole number.');
    await type(input, '9007199254740993');
    expect(inOption('port', 'option-error')?.textContent).toContain('9007199254740991');
    expect(params()).toEqual({});
    await type(input, '');
    expect(inOption('port', 'option-error')).toBeNull();
    await type(input, '8080');
    expect(params()).toEqual({ port: 8080 });
  });

  it('float uses the decimal keyboard', async () => {
    await open(moduleFixture('user'));
    await openAdvanced();
    const input = inOption<HTMLInputElement>('expires', 'option-input') as HTMLInputElement;
    expect(input.inputMode).toBe('decimal');
    await type(input, '1422403387.5');
    expect(params()).toEqual({ expires: 1422403387.5 });
  });

  it('text: textarea for long text, "0644" stays text, no quotes in the hint', async () => {
    await open(moduleFixture('copy'));
    expect(inOption('content', 'option-input')?.tagName).toBe('TEXTAREA');
    expect(inOption('src', 'option-input')?.tagName).toBe('INPUT');
    await type(inOption('content', 'option-input'), 'a\n  {{ b }}\n');
    await type(inOption('mode', 'option-input'), '0644');
    expect(params()).toEqual({ content: 'a\n  {{ b }}\n', mode: '0644' });
    const hint = inOption('mode', 'mode-hint')?.textContent ?? '';
    expect(hint).toContain('0644');
    expect(hint).not.toMatch(/["']/);
    expect(inOption('src', 'mode-hint')).toBeNull();
  });

  it('a stored text with line breaks is shown completely in a textarea', async () => {
    await open(moduleFixture('shell'), { params: { cmd: 'set -e\necho 1' } });
    const input = inOption<HTMLTextAreaElement>('cmd', 'option-input');
    expect(input?.tagName).toBe('TEXTAREA');
    expect(input?.value).toBe('set -e\necho 1');
  });

  it('list: Enter and blur add, duplicates stay, items can be removed', async () => {
    await open(moduleFixture('command'), { params: { argv: ['echo'] } });
    const input = inOption<HTMLInputElement>('argv', 'list-input') as HTMLInputElement;
    const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
    input.value = 'a b';
    input.dispatchEvent(enter);
    expect(enter.defaultPrevented).toBe(true);
    expect(input.value).toBe('');
    await settle();
    input.value = 'echo';
    input.dispatchEvent(new Event('blur'));
    await settle();
    input.dispatchEvent(new Event('blur'));
    await settle();
    expect(params()).toEqual({ argv: ['echo', 'a b', 'echo'] });

    option('argv').querySelector<HTMLButtonElement>('[data-testid="list-remove"]')?.click();
    await settle();
    expect(params()).toEqual({ argv: ['a b', 'echo'] });
    expect([...option('argv').querySelectorAll('.text')].map((e) => e.textContent)).toEqual([
      'a b',
      'echo',
    ]);
  });

  it('list: text that was not added yet already belongs to the params', async () => {
    await open(moduleFixture('command'), { params: { argv: ['echo'] } });
    const input = inOption<HTMLInputElement>('argv', 'list-input') as HTMLInputElement;
    const tags = () => option('argv').querySelectorAll('[data-testid="list-item"]').length;
    await type(input, 'a');
    await type(input, 'a b');
    expect(params()).toEqual({ argv: ['echo', 'a b'] });
    expect(tags()).toBe(1);
    expect(input.value).toBe('a b');

    await type(input, ' ');
    expect(params()).toEqual({ argv: ['echo'] });

    await type(input, 'c');
    option('argv').querySelector<HTMLButtonElement>('[data-testid="list-remove"]')?.click();
    await settle();
    expect(params()).toEqual({ argv: ['c'] });
    expect(tags()).toBe(0);
    input.dispatchEvent(new Event('blur'));
    await settle();
    expect(params()).toEqual({ argv: ['c'] });
    expect(tags()).toBe(1);
    expect(input.value).toBe('');
  });

  it('list: typed text stays with its task when another one of the same module is shown', async () => {
    await open(moduleFixture('command'));
    await type(inOption<HTMLInputElement>('argv', 'list-input'), 'first');
    const first = task;
    task = buildTaskForm({ moduleFqcn: 'ansible.builtin.command', name: 'Second' });
    fixture.componentRef.setInput('task', task);
    await settle();
    const input = inOption<HTMLInputElement>('argv', 'list-input') as HTMLInputElement;
    expect(input.value).toBe('');
    input.dispatchEvent(new Event('blur'));
    await settle();
    expect(params()).toEqual({});
    expect(first.controls.params.toParams()).toEqual({ argv: ['first'] });
  });

  it('dict: rows, and an error for a repeated key', async () => {
    await open(syntheticModule({ env: { type: 'dict' } }), { params: { env: { A: '1' } } });
    inOption('env', 'dict-add')?.click();
    await settle();
    const inputs = () => [...option('env').querySelectorAll('input')];
    expect(inputs().map((i) => i.value)).toEqual(['A', '1', '', '']);
    await type(inputs()[2], 'A');
    expect(inOption('env', 'option-error')?.textContent).toContain('only once');
    expect(task.controls.params.blocksSave()).toBe(true);
    await type(inputs()[2], 'B');
    await type(inputs()[3], '2');
    expect(inOption('env', 'option-error')).toBeNull();
    expect(params()).toEqual({ env: { A: '1', B: '2' } });
  });

  it('shows defaults and constraints as hints only', async () => {
    await open(moduleFixture('copy'));
    expect(inOption('content', 'option-constraint')?.textContent).toBe(
      'Set either content or src.',
    );
    await openAdvanced();
    expect(inOption('force', 'option-default')?.textContent?.trim()).toBe('Default: yes');
    expect(await (await select('option-select', 'force')).getValueText()).toBe('Not set');
    expect(params()).toEqual({});
  });

  it('shows the required error after a visit', async () => {
    await open(moduleFixture('copy'));
    expect(inOption('dest', 'option-error')).toBeNull();
    inOption('dest', 'option-input')?.dispatchEvent(new Event('blur'));
    await settle();
    expect(inOption('dest', 'option-error')?.textContent).toBe('This option is required.');
  });

  it('opens the advanced options when one of them is set', async () => {
    await open(moduleFixture('copy'), { params: { backup: true } });
    expect(byId('advanced')?.querySelector('summary')?.textContent).toContain('1 set');
    expect(option('backup')).not.toBeNull();
  });

  it('renders markup in a real description and HTML in it as text', async () => {
    const copy = structuredClone(moduleFixture('copy'));
    copy.options['src'].description = [
      'Use O(content) <img src=x onerror=alert(1)> or L(this,javascript:alert(1)).',
    ];
    await open(copy);
    const help = option('src').querySelector('.help');
    expect(help?.querySelector('code')?.textContent).toBe('content');
    expect(help?.textContent).toContain('<img src=x onerror=alert(1)>');
    expect(el.querySelector('img')).toBeNull();
    expect(help?.querySelector('a')).toBeNull();
  });

  it('says that values are literal', async () => {
    await open(moduleFixture('debug'));
    expect(byId('literal-notice')?.textContent).toContain('{{ }} is shown as text');
  });

  it('warns about a disabled module; the form still works', async () => {
    await open({ ...moduleFixture('debug'), isEnabled: false }, { params: { msg: 'x' } });
    expect(byId('module-disabled')?.textContent).toContain('is disabled');
    await type(inOption('msg', 'option-input'), 'y');
    expect(params()).toEqual({ msg: 'y' });
  });

  it('no warning for an enabled module', async () => {
    await open(moduleFixture('debug'));
    expect(byId('module-disabled')).toBeNull();
  });

  it('kept params: unknown option and wrong type are read-only until removed', async () => {
    await open(moduleFixture('wait_for'), { params: { gone: '<b>x</b>', port: 'http' } });
    const kept = (name: string) => el.querySelector<HTMLElement>(`[data-kept="${name}"]`);
    expect(kept('gone')?.textContent).toContain('no longer exists');
    expect(kept('gone')?.querySelector('pre')?.textContent).toBe('"<b>x</b>"');
    expect(kept('port')?.textContent).toContain('does not fit');
    expect(inOption('port', 'option-input')).toBeNull();
    expect(params()).toEqual({ gone: '<b>x</b>', port: 'http' });

    for (const name of ['gone', 'port']) {
      kept(name)?.querySelector('button')?.click();
      await settle();
      expect(kept(name)).toBeNull();
    }
    expect(params()).toEqual({});
    await type(inOption('port', 'option-input'), '80');
    expect(params()).toEqual({ port: 80 });
  });

  it('shows an unsupported option without a control', async () => {
    await open(syntheticModule({ data: { type: 'json' } }));
    expect(inOption('data', 'option-unsupported')?.textContent).toContain('not supported in APM');
    expect(option('data').querySelector('input, mat-select, textarea')).toBeNull();
  });

  it('a failed load keeps the stored values and can be repeated', async () => {
    await show('ansible.builtin.debug', { params: { msg: 'x' } });
    const request = backend.expectOne(API + 'ansible.builtin.debug');
    expect(request.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    request.flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(byId('module-failed')).not.toBeNull();
    expect(params()).toEqual({ msg: 'x' });

    byId('module-retry')?.click();
    await settle();
    backend.expectOne(API + 'ansible.builtin.debug').flush(moduleFixture('debug'));
    await settle();
    expect(inOption<HTMLTextAreaElement>('msg', 'option-input')?.value).toBe('x');
  });

  describe('focus on an option', () => {
    let answers: boolean[];
    const focus = async (name: string | null) => {
      answers = [];
      const listener = fixture.componentInstance.optionFocused.subscribe((found) =>
        answers.push(found),
      );
      fixture.componentRef.setInput('focusOption', name);
      await settle();
      listener.unsubscribe();
    };
    const active = () => document.activeElement as HTMLElement;
    beforeEach(() => document.body.focus());
    afterEach(() => fixture.nativeElement.remove());

    it('text, select, and an option under Advanced', async () => {
      await open(moduleFixture('copy'));
      document.body.append(fixture.nativeElement);
      await focus('dest');
      expect(active()).toBe(option('dest').querySelector('input'));
      expect(answers).toEqual([true]);
      expect(byId<HTMLDetailsElement>('advanced')?.open).toBe(false);
      await focus('backup');
      expect(byId<HTMLDetailsElement>('advanced')?.open).toBe(true);
      expect(active()).toBe(option('backup').querySelector('mat-select'));
      expect(answers).toEqual([true]);
    });

    it('waits for the definition', async () => {
      await show('ansible.builtin.copy');
      document.body.append(fixture.nativeElement);
      await focus('dest');
      expect(answers).toEqual([]);
      const listener = fixture.componentInstance.optionFocused.subscribe((f) => answers.push(f));
      backend.expectOne(API + 'ansible.builtin.copy').flush(moduleFixture('copy'));
      await settle();
      listener.unsubscribe();
      expect(answers).toEqual([true]);
      expect(active()).toBe(option('dest').querySelector('input'));
    });

    it('a definition that cannot be loaded, an unknown option', async () => {
      await show('ansible.builtin.copy');
      backend.expectOne(API + 'ansible.builtin.copy').flush(null, { status: 500, statusText: 'x' });
      await settle();
      await focus('dest');
      expect(answers).toEqual([false]);
      byId('module-retry')?.click();
      await focus(null);
      backend.match(() => true).forEach((r) => r.flush(moduleFixture('copy')));
      await settle();
      await focus('nope"]');
      expect(answers).toEqual([false]);
    });

    it('a kept value and an unsupported option: the row, never the Remove button', async () => {
      await open(syntheticModule({ known: { type: 'int' }, odd: { type: 'weird' as 'str' } }), {
        params: { gone: 'x', known: 'text' },
      });
      document.body.append(fixture.nativeElement);
      for (const name of ['gone', 'known', 'odd']) {
        await focus(name);
        expect(answers).toEqual([true]);
        expect(active().dataset['kept'] ?? active().dataset['option']).toBe(name);
      }
    });
  });

  describe('condition and settings', () => {
    const condition = { fact: 'distribution', operator: '!=', value: 'Ubuntu' } as const;

    it('is disabled without gather_facts, kept, and can be cleared', async () => {
      await open(moduleFixture('debug'), { condition }, false);
      const fact = await select('condition-fact');
      expect(await fact.isDisabled()).toBe(true);
      expect(await fact.getValueText()).toBe('distribution');
      expect(byId('condition-disabled')).not.toBeNull();
      const clear = byId<HTMLButtonElement>('condition-clear');
      expect(clear?.disabled).toBe(false);
      clear?.click();
      await settle();
      expect(byId<HTMLInputElement>('condition-value')?.value).toBe('');
      expect(await fact.getValueText()).toBe('No condition');
      expect(await fact.isDisabled()).toBe(true);
    });

    it('names the missing part and checks the pattern', async () => {
      await open(moduleFixture('debug'));
      expect(byId('condition-problem')).toBeNull();
      const input = byId<HTMLInputElement>('condition-value');
      await type(input, 'a b');
      expect(byId('condition-problem')?.textContent).toContain('Choose a fact');
      input?.dispatchEvent(new Event('blur'));
      await settle();
      expect(byId('condition')?.querySelector('mat-error')?.textContent).toContain('1–64');
      await type(input, '');
      await (await select('condition-fact')).clickOptions({ text: 'os_family' });
      expect(byId('condition-problem')?.textContent).toContain('Enter a value');
    });

    it('become: inherit, yes, no; changed_when: not set, true, false', async () => {
      await open(moduleFixture('debug'), { become: false, changedWhen: true });
      const become = await select('task-become');
      const changed = await select('task-changed-when');
      expect(await become.getValueText()).toBe('no');
      expect(await changed.getValueText()).toBe('true');
      await become.clickOptions({ text: 'Inherit from the play' });
      await changed.clickOptions({ text: 'false' });
      expect(task.controls.become.value).toBeNull();
      expect(task.controls.changedWhen.value).toBe(false);
      expect(byId('changed-when-hint')).toBeNull();
    });

    it.each(['command', 'shell'])('%s has the changed_when hint', async (module) => {
      await open(moduleFixture(module));
      expect(byId('changed-when-hint')?.textContent).toContain('no-changed-when');
    });
  });
});
