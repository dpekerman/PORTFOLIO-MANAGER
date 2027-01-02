import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { BreakpointStore } from './breakpoint.store';
import {
  GridColumnStore,
  isCustomisedLayout,
  resolveEditablePrefs,
  resolveKeys,
} from './grid-column.store';
import { ColumnPreference, GRID_REGISTRY, GridDef, resolveHandsetKeys } from './grid-registry';
import { UserPreferencesStore } from './user-preferences.store';

const LS_KEY = 'pm_grid_columns_v1';

const grid: GridDef = {
  id: 'test-grid',
  label: 'Test',
  page: 'Test',
  pageIcon: 'grid_on',
  columns: [
    { key: 'a', label: 'A' },
    { key: 'b', label: 'B' },
    { key: 'c', label: 'C', defaultHidden: true },
    { key: 'actions', label: 'Actions', pinned: true },
  ],
};

/** Same grid with a responsive priority on `a` plus the config gear column. */
const responsiveGrid: GridDef = {
  ...grid,
  columns: [
    { key: 'a', label: 'A', priority: 'primary' },
    { key: 'b', label: 'B' },
    { key: 'c', label: 'C', priority: 'secondary' },
    { key: 'actions', label: 'Actions', pinned: true },
    { key: 'colConfig', label: '', pinned: true },
  ],
};

describe('resolveKeys', () => {
  it('returns every registered column when nothing is saved', () => {
    expect(resolveKeys(grid, undefined)).toEqual(['a', 'b', 'c', 'actions']);
  });

  it('honours saved order and visibility', () => {
    const prefs: ColumnPreference[] = [
      { key: 'b', visible: true },
      { key: 'c', visible: false },
      { key: 'a', visible: true },
    ];
    expect(resolveKeys(grid, prefs)).toEqual(['b', 'a', 'actions']);
  });

  it('drops columns that no longer exist in the registry', () => {
    const prefs: ColumnPreference[] = [
      { key: 'gone', visible: true },
      { key: 'a', visible: true },
    ];
    expect(resolveKeys(grid, prefs)).toEqual(['a', 'b', 'c', 'actions']);
  });

  it('appends columns added to the registry after the preference was saved', () => {
    const prefs: ColumnPreference[] = [{ key: 'b', visible: true }];
    expect(resolveKeys(grid, prefs)).toEqual(['b', 'a', 'c', 'actions']);
  });

  it('always puts pinned columns last', () => {
    const prefs: ColumnPreference[] = [
      { key: 'actions', visible: true },
      { key: 'a', visible: true },
    ];
    expect(resolveKeys(grid, prefs)).toEqual(['a', 'b', 'c', 'actions']);
  });
});

describe('resolveEditablePrefs', () => {
  it('lists non-pinned columns as visible when nothing is saved', () => {
    expect(resolveEditablePrefs(grid, undefined)).toEqual([
      { key: 'a', visible: true },
      { key: 'b', visible: true },
      { key: 'c', visible: true },
    ]);
  });

  it('keeps hidden columns so they can be toggled back on', () => {
    const prefs: ColumnPreference[] = [
      { key: 'b', visible: false },
      { key: 'a', visible: true },
    ];
    expect(resolveEditablePrefs(grid, prefs)).toEqual([
      { key: 'b', visible: false },
      { key: 'a', visible: true },
      { key: 'c', visible: false },
    ]);
  });

  it('skips removed columns and never returns pinned ones', () => {
    const prefs: ColumnPreference[] = [
      { key: 'gone', visible: true },
      { key: 'actions', visible: true },
      { key: 'a', visible: true },
    ];
    expect(resolveEditablePrefs(grid, prefs).map((p) => p.key)).toEqual(['a', 'b', 'c']);
  });
});

describe('opt-in respectDefaultHiddenWhenUnsaved + required (PM-029)', () => {
  const optIn: GridDef = {
    ...grid,
    respectDefaultHiddenWhenUnsaved: true,
    columns: [
      { key: 'a', label: 'A', required: true },
      { key: 'b', label: 'B' },
      { key: 'c', label: 'C', defaultHidden: true },
      { key: 'actions', label: 'Actions', pinned: true },
    ],
  };

  it('shows only default columns when nothing is saved, and the editable list marks extras hidden', () => {
    expect(resolveKeys(optIn, undefined)).toEqual(['a', 'b', 'actions']);
    expect(resolveEditablePrefs(optIn, undefined)).toEqual([
      { key: 'a', visible: true },
      { key: 'b', visible: true },
      { key: 'c', visible: false },
    ]);
  });

  it('keeps a default-hidden column hidden when it is added after a layout was saved', () => {
    const saved: ColumnPreference[] = [
      { key: 'b', visible: true },
      { key: 'a', visible: true },
    ];
    expect(resolveKeys(optIn, saved)).toEqual(['b', 'a', 'actions']);
    expect(resolveEditablePrefs(optIn, saved)).toContainEqual({ key: 'c', visible: false });
  });

  it('re-shows a required column that a persisted layout had hidden', () => {
    const saved: ColumnPreference[] = [
      { key: 'a', visible: false },
      { key: 'b', visible: true },
      { key: 'c', visible: true },
    ];
    expect(resolveKeys(optIn, saved)).toEqual(['a', 'b', 'c', 'actions']);
    expect(resolveEditablePrefs(optIn, saved)[0]).toEqual({ key: 'a', visible: true });
  });

  it('detects customisation against the opted-in defaults', () => {
    expect(isCustomisedLayout(optIn, resolveEditablePrefs(optIn, undefined))).toBe(false);
    expect(
      isCustomisedLayout(optIn, [
        { key: 'a', visible: true },
        { key: 'b', visible: true },
        { key: 'c', visible: true },
      ]),
    ).toBe(true);
    expect(isCustomisedLayout(grid, resolveEditablePrefs(grid, undefined))).toBe(false);
  });

  it('shows Market R and Setup Quality by default on both perspectives, Manual R on Swing only', () => {
    const def = GRID_REGISTRY.find((d) => d.id === 'trading-opportunities')!;
    expect(resolveKeys(def, undefined, 'Swing')).toEqual([
      'symbol',
      'swing',
      'rr',
      'setupQuality',
      'manualR',
      'fibSwing',
      'risk',
      'fit',
      'candidateAction',
      'intradayStatus',
      'finalAction',
      'heldRole',
      'sectorHeat',
      'sector',
    ]);
    expect(resolveKeys(def, undefined, 'Strategic')).toEqual([
      'symbol',
      'strategic',
      'rr',
      'setupQuality',
      'risk',
      'fit',
      'candidateAction',
      'intradayStatus',
      'finalAction',
      'heldRole',
      'sectorHeat',
      'sector',
    ]);
    expect(
      resolveEditablePrefs(def, undefined, 'Swing').find((pref) => pref.key === 'setupKind')
        ?.visible,
    ).toBe(false);
  });
});

describe('insertAfter (PM-015 saved-layout reconciliation)', () => {
  const g: GridDef = {
    ...grid,
    columns: [
      { key: 'a', label: 'A' },
      { key: 'type', label: 'Type' },
      { key: 'life', label: 'Life', insertAfter: 'type' },
      { key: 'x', label: 'X' },
      { key: 'myAction', label: 'My action' },
      { key: 'actions', label: 'Actions', pinned: true },
    ],
  };

  it('inserts the new column right after its anchor in a saved custom layout, keeping everything else', () => {
    const prefs: ColumnPreference[] = [
      { key: 'myAction', visible: true },
      { key: 'x', visible: false },
      { key: 'type', visible: true },
      { key: 'a', visible: true },
    ];
    expect(resolveKeys(g, prefs)).toEqual(['myAction', 'type', 'life', 'a', 'actions']);
    expect(resolveEditablePrefs(g, prefs)).toEqual([
      { key: 'myAction', visible: true },
      { key: 'x', visible: false },
      { key: 'type', visible: true },
      { key: 'life', visible: true },
      { key: 'a', visible: true },
    ]);
  });

  it('still places it after a HIDDEN anchor in the config list and leaves the anchor hidden', () => {
    const prefs: ColumnPreference[] = [
      { key: 'a', visible: true },
      { key: 'type', visible: false },
      { key: 'x', visible: true },
      { key: 'myAction', visible: true },
    ];
    expect(resolveEditablePrefs(g, prefs).map((p) => p.key)).toEqual([
      'a',
      'type',
      'life',
      'x',
      'myAction',
    ]);
    expect(resolveKeys(g, prefs)).toEqual(['a', 'life', 'x', 'myAction', 'actions']);
  });

  it('appends when the anchor is absent from the saved layout', () => {
    const prefs: ColumnPreference[] = [{ key: 'a', visible: true }];
    expect(resolveEditablePrefs(g, prefs).map((p) => p.key)).toEqual([
      'a',
      'type',
      'life',
      'x',
      'myAction',
    ]);
  });

  it('does not move or reset a column the user already has saved', () => {
    const prefs: ColumnPreference[] = [
      { key: 'life', visible: false },
      { key: 'a', visible: true },
      { key: 'type', visible: true },
    ];
    expect(resolveEditablePrefs(g, prefs).slice(0, 3)).toEqual(prefs);
  });

  it('columns without insertAfter are still appended (unchanged behaviour)', () => {
    expect(resolveKeys(grid, [{ key: 'b', visible: true }])).toEqual(['b', 'a', 'c', 'actions']);
  });

  it('the real Signal Tracker grid shows Lifecycle immediately after Signal Type, before My Action, by default and for old layouts', () => {
    const def = GRID_REGISTRY.find((d) => d.id === 'signals-audit')!;
    const keys = resolveKeys(def, undefined);
    expect(keys.indexOf('lifecycleStatus')).toBe(keys.indexOf('signalType') + 1);
    expect(keys.indexOf('lifecycleStatus')).toBeLessThan(keys.indexOf('myAction'));

    const oldLayout: ColumnPreference[] = [
      'symbol',
      'signalDate',
      'signalType',
      'source',
      'myAction',
    ].map((key) => ({ key, visible: true }));
    const old = resolveKeys(def, oldLayout);
    expect(old.slice(0, 4)).toEqual(['symbol', 'signalDate', 'signalType', 'lifecycleStatus']);
    expect(old.indexOf('lifecycleStatus')).toBeLessThan(old.indexOf('myAction'));
  });
});

describe('resolveHandsetKeys', () => {
  const visible = ['a', 'b', 'c', 'actions', 'colConfig'];

  it('keeps primary and pinned columns and drops the config column', () => {
    expect(resolveHandsetKeys(responsiveGrid, visible)).toEqual(['a', 'actions']);
  });

  it('returns every visible column except the config one when showAll is set', () => {
    expect(resolveHandsetKeys(responsiveGrid, visible, true)).toEqual(['a', 'b', 'c', 'actions']);
  });

  it('falls back to all visible columns when the grid declares no primary column', () => {
    expect(resolveHandsetKeys(grid, ['a', 'b', 'actions'])).toEqual(['a', 'b', 'actions']);
  });

  it('never resurrects a column the user hid on desktop', () => {
    expect(resolveHandsetKeys(responsiveGrid, ['b', 'actions'])).toEqual(['actions']);
  });

  it('preserves the user-configured order', () => {
    const reordered = { ...responsiveGrid };
    reordered.columns = [{ key: 'b', label: 'B', priority: 'primary' }, ...responsiveGrid.columns];
    expect(resolveHandsetKeys(reordered, ['b', 'a', 'actions'])).toEqual(['b', 'a', 'actions']);
  });
});

describe('GRID_REGISTRY handset priorities', () => {
  const withPrimary = GRID_REGISTRY.filter((g) => g.columns.some((c) => c.priority === 'primary'));

  it('keeps every opted-in grid to a phone-sized set of default-visible primary columns', () => {
    for (const g of withPrimary) {
      const primary = g.columns.filter((c) => c.priority === 'primary');
      expect(primary.length, g.id).toBeLessThanOrEqual(9);
      expect(
        primary.some((c) => c.defaultHidden),
        `${g.id} has a default-hidden primary column`,
      ).toBe(false);
    }
  });

  it.each(['portfolio-stocks', 'portfolio-options'])(
    '%s keeps its identifying column and row actions on a handset',
    (id) => {
      const g = GRID_REGISTRY.find((x) => x.id === id)!;
      const visible = g.columns.filter((c) => !c.defaultHidden).map((c) => c.key);
      const keys = resolveHandsetKeys(g, visible);
      expect(keys[0]).toBe(g.columns[0].key);
      expect(keys.some((k) => k.endsWith('actions'))).toBe(true);
      expect(keys).not.toContain('colConfig');
    },
  );
});

describe('GridColumnStore', () => {
  const dbValue = signal<unknown>(null);
  const userPrefs = { get: vi.fn(() => dbValue()), set: vi.fn(), remove: vi.fn() };
  const isHandset = signal(false);

  beforeEach(() => {
    localStorage.clear();
    dbValue.set(null);
    isHandset.set(false);
    userPrefs.set.mockReset();
    userPrefs.remove.mockReset();
    TestBed.configureTestingModule({
      providers: [
        { provide: UserPreferencesStore, useValue: userPrefs },
        {
          provide: BreakpointStore,
          useValue: {
            isHandset,
            isTablet: signal(false),
            isDesktop: signal(true),
          },
        },
      ],
    });
  });

  function store(): InstanceType<typeof GridColumnStore> {
    const s = TestBed.inject(GridColumnStore);
    TestBed.tick();
    return s;
  }

  it('exposes the registry', () => {
    expect(store().grids).toBe(GRID_REGISTRY);
  });

  it('returns the same cached signal instance per gridId', () => {
    const s = store();
    expect(s.getColumnKeys('watchlist')).toBe(s.getColumnKeys('watchlist'));
    expect(s.getColumnKeys('watchlist')).not.toBe(s.getColumnKeys('scanner'));
  });

  it('defaults Fibonacci to the Swing grids and allows Strategic users to opt in', () => {
    const s = store();
    const gridId = 'trading-opportunities';
    expect(s.getColumnKeys('swing-open-trades')()).toContain('fibSwing');
    expect(s.getColumnKeys(gridId, 'Swing')()).toContain('fibSwing');
    expect(s.getColumnKeys(gridId, 'Strategic')()).not.toContain('fibSwing');
    expect(s.getEditablePrefs(gridId, 'Strategic').find((pref) => pref.key === 'fibSwing')?.visible).toBe(false);
    expect(s.getColumnKeys(gridId, 'Swing')).toBe(s.getColumnKeys(gridId, 'Swing'));
    expect(s.getColumnKeys(gridId, 'Swing')).not.toBe(s.getColumnKeys(gridId, 'Strategic'));
  });

  it('returns an empty list for an unknown grid', () => {
    expect(store().getColumnKeys('nope')()).toEqual([]);
  });

  it('reads saved preferences from localStorage on creation', () => {
    localStorage.setItem(
      LS_KEY,
      JSON.stringify({ 'portfolio-cash': [{ key: 'amount', visible: true }] }),
    );

    expect(store().getColumnKeys('portfolio-cash')()).toEqual([
      'amount',
      'description',
      'addedAt',
      'cashAccountType',
      'cashActions',
      'colConfig',
    ]);
  });

  it('migrates the legacy Opportunities columns into both strategy profiles', () => {
    const legacy = [
      { key: 'symbol', visible: true },
      { key: 'swing', visible: true },
      { key: 'strategic', visible: false },
    ];
    localStorage.setItem(LS_KEY, JSON.stringify({ 'trading-opportunities': legacy }));

    const s = store();
    expect(s.getColumnKeys('trading-opportunities', 'Swing')()).not.toContain('strategic');
    expect(s.getColumnKeys('trading-opportunities', 'Swing')()).toContain('manualR');
    expect(s.getColumnKeys('trading-opportunities', 'Strategic')()).not.toContain('manualR');
  });

  it('loads versioned preferences without changing saved order or visibility', () => {
    const saved: ColumnPreference[] = [
      { key: 'symbol', visible: true },
      { key: 'manualR', visible: false },
      { key: 'swing', visible: true },
    ];
    localStorage.setItem(
      LS_KEY,
      JSON.stringify({ schemaVersion: 2, grids: { 'trading-opportunities:swing': saved } }),
    );

    const s = store();
    expect(s.getColumnKeys('trading-opportunities', 'Swing')().slice(0, 3)).toEqual([
      'symbol',
      'swing',
      'rr',
    ]);
    expect(
      s.getEditablePrefs('trading-opportunities', 'Swing').find((pref) => pref.key === 'manualR')
        ?.visible,
    ).toBe(false);
  });

  it('saves and resets only the active Opportunities column profile', () => {
    const s = store();
    const gridId = 'trading-opportunities';
    const definition = GRID_REGISTRY.find((g) => g.id === gridId)!;
    const base = definition.columns
      .filter((column) => !column.pinned)
      .map(({ key, defaultHidden }) => ({
        key,
        visible: !defaultHidden,
      }));
    const swing = base.map((pref) => ({
      ...pref,
      visible: pref.key === 'symbol' || pref.key === 'swing',
    }));
    const strategic = base.map((pref) => ({
      ...pref,
      visible: pref.key === 'symbol' || pref.key === 'strategic',
    }));

    s.updatePrefs(gridId, swing, 'Swing');
    s.updatePrefs(gridId, strategic, 'Strategic');
    expect(s.getColumnKeys(gridId, 'Swing')()).toContain('swing');
    expect(s.getColumnKeys(gridId, 'Swing')()).not.toContain('strategic');
    expect(s.getColumnKeys(gridId, 'Strategic')()).toContain('strategic');
    expect(s.getColumnKeys(gridId, 'Strategic')()).not.toContain('swing');

    s.resetGrid(gridId, 'Strategic');
    expect(s.getColumnKeys(gridId, 'Strategic')()).toEqual(
      resolveKeys(definition, undefined, 'Strategic'),
    );
    expect(s.getColumnKeys(gridId, 'Swing')()).toContain('swing');
    expect(s.getColumnKeys(gridId, 'Swing')()).not.toContain('strategic');
  });

  it('writes updates to localStorage and through to the DB', () => {
    const s = store();
    const prefs: ColumnPreference[] = [
      { key: 'amount', visible: true },
      { key: 'description', visible: false },
    ];

    s.updatePrefs('portfolio-cash', prefs);

    expect(s.getColumnKeys('portfolio-cash')()).toEqual([
      'amount',
      'addedAt',
      'cashAccountType',
      'cashActions',
      'colConfig',
    ]);
    const stored = { schemaVersion: 2, grids: { 'portfolio-cash': prefs } };
    expect(JSON.parse(localStorage.getItem(LS_KEY)!)).toEqual(stored);
    expect(userPrefs.set).toHaveBeenCalledWith(LS_KEY, stored);
  });

  it('resetGrid restores defaults for one grid only', () => {
    const s = store();
    s.updatePrefs('portfolio-cash', [{ key: 'amount', visible: true }]);
    s.updatePrefs('watchlist', [{ key: 'symbol', visible: true }]);

    s.resetGrid('portfolio-cash');

    expect(s.getColumnKeys('portfolio-cash')()).toEqual(
      GRID_REGISTRY.find((g) => g.id === 'portfolio-cash')!.columns.map((c) => c.key),
    );
    expect(JSON.parse(localStorage.getItem(LS_KEY)!)).toEqual({
      schemaVersion: 2,
      grids: { watchlist: [{ key: 'symbol', visible: true }] },
    });
  });

  it('resetAll clears storage and the DB key', () => {
    const s = store();
    s.updatePrefs('portfolio-cash', [{ key: 'amount', visible: true }]);

    s.resetAll();

    expect(localStorage.getItem(LS_KEY)).toBeNull();
    expect(userPrefs.remove).toHaveBeenCalledWith(LS_KEY);
    expect(s.getColumnKeys('portfolio-cash')()).toEqual(
      GRID_REGISTRY.find((g) => g.id === 'portfolio-cash')!.columns.map((c) => c.key),
    );
  });

  it('lets DB preferences overlay localStorage once they load', () => {
    localStorage.setItem(
      LS_KEY,
      JSON.stringify({ 'portfolio-cash': [{ key: 'amount', visible: true }] }),
    );
    const s = store();
    expect(s.getColumnKeys('portfolio-cash')()[0]).toBe('amount');

    dbValue.set({ 'portfolio-cash': [{ key: 'addedAt', visible: true }] });
    TestBed.tick();
    expect(s.getColumnKeys('portfolio-cash')()[0]).toBe('addedAt');
  });

  it('getEditablePrefs excludes pinned columns', () => {
    const keys = store()
      .getEditablePrefs('portfolio-cash')
      .map((p) => p.key);
    expect(keys).toEqual(['description', 'amount', 'addedAt', 'cashAccountType']);
  });

  describe('getResponsiveColumnKeys', () => {
    const GRID = 'transactions-stocks';

    it('returns the same cached signal instance per gridId', () => {
      const s = store();
      expect(s.getResponsiveColumnKeys(GRID)).toBe(s.getResponsiveColumnKeys(GRID));
      expect(s.getResponsiveColumnKeys(GRID)).not.toBe(s.getResponsiveColumnKeys('watchlist'));
    });

    it('is identical to the desktop keys on a wide viewport', () => {
      const s = store();
      for (const g of GRID_REGISTRY) {
        expect(s.getResponsiveColumnKeys(g.id)()).toEqual(s.getColumnKeys(g.id)());
      }
    });

    it('collapses to primary + pinned columns on a handset', () => {
      const s = store();
      isHandset.set(true);

      expect(s.getResponsiveColumnKeys(GRID)()).toEqual([
        'tx_type',
        'tx_symbol',
        'tx_shares',
        'tx_avg_cost',
        'tx_open_date',
        'tx_gain_loss',
        'tx_diff_dollar',
        'tx_actions',
      ]);
    });

    it('falls back to every visible column for a grid without priorities', () => {
      const s = store();
      isHandset.set(true);

      const expected = s
        .getColumnKeys('portfolio-cash')()
        .filter((k) => k !== 'colConfig');
      expect(s.getResponsiveColumnKeys('portfolio-cash')()).toEqual(expected);
    });

    it('reveals every visible column when showAllColumnsOnHandset is on', () => {
      const s = store();
      isHandset.set(true);
      s.setShowAllColumnsOnHandset(true);

      expect(s.getResponsiveColumnKeys(GRID)()).toEqual(
        s
          .getColumnKeys(GRID)()
          .filter((k) => k !== 'colConfig'),
      );

      s.setShowAllColumnsOnHandset(false);
      expect(s.getResponsiveColumnKeys(GRID)()).toHaveLength(8);
    });

    it('honours columns the user hid on desktop', () => {
      const s = store();
      s.updatePrefs(GRID, [
        { key: 'tx_symbol', visible: false },
        { key: 'tx_type', visible: true },
      ]);
      isHandset.set(true);

      expect(s.getResponsiveColumnKeys(GRID)()).not.toContain('tx_symbol');
      expect(s.getResponsiveColumnKeys(GRID)()).toContain('tx_type');
    });

    it('never writes saved preferences, localStorage or the DB', () => {
      const s = store();
      const before = JSON.stringify(localStorage.getItem(LS_KEY));
      isHandset.set(true);

      s.getResponsiveColumnKeys(GRID)();
      s.setShowAllColumnsOnHandset(true);
      s.getResponsiveColumnKeys(GRID)();

      expect(JSON.stringify(localStorage.getItem(LS_KEY))).toBe(before);
      expect(userPrefs.set).not.toHaveBeenCalled();
      expect(s.prefs()).toEqual({ schemaVersion: 2, grids: {} });
      // ...and the desktop projection is untouched once the viewport grows again
      isHandset.set(false);
      expect(s.getResponsiveColumnKeys(GRID)()).toEqual(s.getColumnKeys(GRID)());
    });

    it('returns an empty list for an unknown grid', () => {
      const s = store();
      isHandset.set(true);
      expect(s.getResponsiveColumnKeys('nope')()).toEqual([]);
    });
  });
});
