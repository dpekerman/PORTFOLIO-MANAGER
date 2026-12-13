import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { PortfolioItem } from '../models/portfolio.models';
import { PortfolioStore } from '../store/portfolio.store';
import { SwingClosePositionService } from './swing-close-position.service';
import { EditPositionDialogData } from '../../features/portfolio/edit-position-dialog/edit-position-dialog.component';

const lot = (id: number, over: Partial<PortfolioItem> = {}): PortfolioItem =>
  ({
    id,
    symbol: 'NOVO.TO',
    companyName: 'Novo',
    shares: 100,
    averageCostBasis: 17,
    accountType: 'TFSA',
    holdingRole: 'Strategic',
    transactionType: 'OPEN',
    openDate: '2026-10-15T00:00:00',
    ...over,
  }) as PortfolioItem;

describe('SwingClosePositionService.openForLot (PM-039 Portfolio action)', () => {
  let items: PortfolioItem[];
  let dialogOpen: ReturnType<typeof vi.fn>;
  let snackOpen: ReturnType<typeof vi.fn>;

  function service(): SwingClosePositionService {
    dialogOpen = vi.fn(() => ({ afterClosed: () => of(undefined) }));
    snackOpen = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: MatDialog, useValue: { open: dialogOpen } },
        { provide: MatSnackBar, useValue: { open: snackOpen } },
        { provide: PortfolioStore, useValue: { summaries: () => items.map((item) => ({ item, quote: null })), updateItem: vi.fn() } },
      ],
    });
    return TestBed.inject(SwingClosePositionService);
  }

  it('closes exactly the clicked lot even when the same ticker is held in other accounts and roles', async () => {
    items = [lot(1), lot(2, { accountType: 'RRSP', holdingRole: 'Swing' }), lot(3, { accountType: 'RRSP' })];
    await service().openForLot(2);

    expect(dialogOpen).toHaveBeenCalledTimes(1); // no picker: the lot is already identified
    const data = dialogOpen.mock.calls[0][1].data as EditPositionDialogData;
    expect(data.item.id).toBe(2);
    expect(data.item.accountType).toBe('RRSP');
    expect(data.item.holdingRole).toBe('Swing');
    expect(data.closePosition?.defaultDecisionSourceClosed).toBeNull();
  });

  it('refuses a lot that is closed, manual or empty and records nothing', async () => {
    items = [lot(1, { transactionType: 'CLOSE' }), lot(2, { isManual: true }), lot(3, { shares: 0 })];
    const svc = service();
    for (const id of [1, 2, 3, 99]) await svc.openForLot(id);

    expect(dialogOpen).not.toHaveBeenCalled();
    expect(snackOpen).toHaveBeenCalledTimes(4);
  });
});
