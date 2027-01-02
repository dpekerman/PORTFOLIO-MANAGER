const GOLDEN_ANGLE = 137.508;
const HUE_RANGE = 360;
const STARTER_ENTRY_KEYS = new Set([
  'FA:STARTER ENTRY',
  'FINAL_ACTION:STARTER ENTRY',
  'STARTER ENTRY',
]);

export function isStarterEntrySignalType(signalType: string): boolean {
  return STARTER_ENTRY_KEYS.has(signalType);
}

export function signalTypeHue(signalType: string, catalog: readonly { key: string }[]): number {
  if (isStarterEntrySignalType(signalType)) {
    return 140;
  }

  const catalogIndex = catalog.findIndex((type) => type.key === signalType);
  if (catalogIndex >= 0) {
    return Math.round(((catalogIndex + 1) * GOLDEN_ANGLE) % HUE_RANGE);
  }

  let hash = 0;
  for (const character of signalType) {
    hash = (hash * 31 + character.charCodeAt(0)) | 0;
  }

  return Math.abs(hash) % HUE_RANGE;
}
