import { convertToParamMap } from '@angular/router';
import { changedQueryParams, lastPageInstead, nextPaging, parsePaging } from './paging';

describe('paging', () => {
  it('parses valid values', () => {
    expect(parsePaging(convertToParamMap({ page: '3', pageSize: '100' }))).toEqual({
      page: 3,
      pageSize: 100,
    });
  });

  it.each([
    ['0', '0'],
    ['-1', '101'],
    ['1.5', 'x'],
    // The API reads a 32-bit integer and answers 400.
    ['2147483648', ''],
  ])('ignores page=%s pageSize=%s', (page, pageSize) => {
    expect(parsePaging(convertToParamMap({ page, pageSize }))).toEqual({ page: 1, pageSize: 20 });
  });

  it('accepts the largest page the API accepts', () => {
    expect(parsePaging(convertToParamMap({ page: '2147483647' })).page).toBe(2147483647);
  });

  it('another page size starts again at page 1', () => {
    const current = { page: 4, pageSize: 20 };
    expect(nextPaging(current, { pageIndex: 4, pageSize: 20 })).toEqual({ page: 5, pageSize: 20 });
    expect(nextPaging(current, { pageIndex: 3, pageSize: 50 })).toEqual({ page: 1, pageSize: 50 });
  });

  it.each([
    [5, 30, [], 2],
    [3, 4, [], 1],
    [2, 0, [], null],
    [1, 30, [], null],
    [2, 30, ['x'], null],
  ])('page %i of %i events with items %j → %j', (page, totalCount, items, expected) => {
    expect(lastPageInstead({ page, pageSize: 20, totalCount, items })).toBe(expected);
  });

  it('removes default and empty values from the URL', () => {
    const defaults = { search: 'x', page: 1, action: null as string | null };
    expect(changedQueryParams({ search: '', page: 1, action: null }, defaults)).toEqual({
      search: null,
      page: null,
      action: null,
    });
    expect(changedQueryParams({ page: 2 }, defaults)).toEqual({ page: 2 });
  });
});
