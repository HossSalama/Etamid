import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DealsService, CompanyDealSummary } from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { AppHeaderComponent } from '../../core/components/app-header/app-header.component';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Company deals list. The design tabs are new/active/completed; "new" is
 * buyer-only in the backend, so sent pending deals get their own filter
 * (status=pending&role=seller) instead of disappearing for the seller.
 */
@Component({
  selector: 'app-company-deals',
  standalone: true,
  imports: [RouterLink, AppHeaderComponent, BottomNavComponent],
  template: `
    <div class="app-screen company-page">
      <app-header [title]="lang.t('company_title')" backUrl="/home">
        <div header-actions>
          <a
            routerLink="/company-deals/new"
            class="btn btn-pill company-new-btn"
          >
            + {{ lang.t('company_new') }}
          </a>
        </div>
      </app-header>

      <main class="app-page-shell">
        <!-- Red greeting hero (same pattern as the individual home greeting). -->
        <section class="company-hero">
          <span class="company-hero-welcome">{{ lang.t('home_welcome_back') }}</span>
          <h1 class="company-hero-name">{{ userName() }}</h1>
        </section>

        <!-- Design tabs: الجديدة / النشطة / المكتملة (backend tab param). -->
        <div class="company-tabs" role="tablist">
          @for (t of tabs; track t) {
            <button
              type="button"
              role="tab"
              class="company-tab"
              [class.active]="tabFilter() === t"
              [attr.aria-selected]="tabFilter() === t"
              (click)="filterTab(t)"
            >
              {{ lang.t('company_tab_' + t) }}
              @if (tabCounts()) {
                <span class="company-tab-count">{{ tabCount(t) }}</span>
              }
            </button>
          }
        </div>

        @if (isLoading()) {
          <div class="app-card" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('company_loading') }}</p>
          </div>
        } @else if (!deals().length) {
          <div class="app-card empty-deals-box" style="padding: 3rem 1.5rem; text-align: center;">
            <span style="font-size: 2.5rem; display: block; margin-bottom: 0.5rem;" aria-hidden="true">🏢</span>
            <h4 style="font-size: 1.1rem; color: #111827; margin-bottom: 0.35rem;">{{ lang.t('company_empty') }}</h4>
            <a routerLink="/company-deals/new" class="btn btn-black" style="margin-top: 1rem;">
              + {{ lang.t('company_new') }}
            </a>
          </div>
        } @else {
          <div class="company-grid">
            @for (deal of deals(); track deal.id) {
              <a class="app-card company-card" [routerLink]="['/company-deals', deal.id]">
                <div class="company-card-date">{{ deal.startDate }} · {{ lang.t('company_role_' + deal.role) }}</div>
                <div class="company-card-header">
                  <div class="company-card-title-group">
                    <strong class="company-deal-title">{{ deal.counterpartyName }}</strong>
                    <span class="company-counterparty">{{ deal.title }}</span>
                  </div>
                  <span class="company-code-pill">
                    <span class="code-number">{{ deal.number }}</span>
                    <span class="code-icon" aria-hidden="true">📄</span>
                  </span>
                </div>

                <div class="company-card-footer">
                  <div class="company-amount-block">
                    <span class="company-total">{{ deal.totalAmount.toLocaleString() }}</span>
                    <span class="company-currency">{{ deal.currency }}</span>
                  </div>
                  <span class="badge" [class]="getStatusBadgeClass(deal.status)">
                    {{ lang.t('company_status_' + deal.status) }}
                  </span>
                </div>
              </a>
            }
          </div>

          @if (hasMore()) {
            <div style="text-align: center; margin-top: 1rem;">
              <button type="button" class="btn btn-outline-coral" (click)="loadMore()">
                {{ lang.t('store_load_more') }}
              </button>
            </div>
          }
        }
      </main>

      <app-bottom-nav activeNav="company" />
    </div>
  `,
  styles: [`
    .company-new-btn {
      background: #ffffff;
      color: #eb5757 !important;
      font-weight: 850;
      min-height: 40px;
      padding: 0.45rem 1rem;
      box-shadow: 0 4px 12px rgba(0, 0, 0, 0.08);
      &:hover {
        background: #fdf2f2;
      }
    }
    .company-hero {
      background: #eb5757;
      background-image: linear-gradient(135deg, #eb5757 0%, #e04848 100%);
      border-radius: 18px;
      padding: 1.25rem 1.5rem;
      color: #ffffff;
      box-shadow: 0 10px 25px rgba(235, 87, 87, 0.22);
    }
    .company-hero-welcome {
      font-size: 0.85rem;
      opacity: 0.9;
      font-weight: 500;
      display: block;
    }
    .company-hero-name {
      font-size: 1.4rem;
      font-weight: 800;
      margin: 0.15rem 0 0;
    }
    .company-filters {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
      margin-bottom: 0.5rem;
    }
    .company-tabs {
      display: flex;
      flex-wrap: wrap;
      gap: 1.5rem;
      border-bottom: 1px solid #e5e7eb;
      margin-bottom: 1.25rem;
    }
    .company-tab {
      background: none;
      border: none;
      border-bottom: 3px solid transparent;
      padding: 0.6rem 0.25rem;
      margin-bottom: -1px;
      cursor: pointer;
      font-family: inherit;
      font-size: 0.95rem;
      font-weight: 700;
      color: #6b7280;
      transition: color 0.15s ease, border-color 0.15s ease;
      &:hover {
        color: #111827;
      }
      &.active {
        color: #eb5757;
        border-bottom-color: #eb5757;
      }
    }
    .company-tab-count {
      margin-inline-start: 0.35rem;
      font-size: 0.75rem;
      font-weight: 800;
      background: #f1f5f9;
      color: #6b7280;
      border-radius: 999px;
      padding: 0.1rem 0.5rem;
    }
    .company-tab.active .company-tab-count {
      background: #ffe4e6;
      color: #eb5757;
    }
    .company-card-date {
      text-align: start;
      color: #9ca3af;
      font-size: 0.8rem;
    }
    .company-code-pill {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      background: #ffe4e6;
      color: #eb5757;
      padding: 0.35rem 0.75rem;
      border-radius: 999px;
      font-weight: 800;
      font-size: 0.85rem;
      flex-shrink: 0;
    }
    .company-filter-chip {
      border: 1px solid #e5e7eb;
      background: #ffffff;
      color: #4b5563;
      border-radius: 999px;
      padding: 0.45rem 1rem;
      cursor: pointer;
      font-family: inherit;
      font-size: 0.85rem;
      font-weight: 700;
      transition: all 0.2s ease;
      user-select: none;
      &:hover {
        background: #f9fafb;
        border-color: #d1d5db;
      }
      &.active {
        background: #eb5757;
        border-color: #eb5757;
        color: #ffffff;
        box-shadow: 0 4px 12px rgba(235, 87, 87, 0.25);
      }
    }
    .company-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
      gap: 1.25rem;
    }
    .company-card {
      display: flex;
      flex-direction: column;
      gap: 1rem;
      text-decoration: none;
      color: inherit;
      transition: transform 0.2s ease, box-shadow 0.2s ease;
      cursor: pointer;
      &:hover {
        transform: translateY(-2px);
        box-shadow: 0 12px 30px rgba(17, 24, 39, 0.08);
      }
    }
    .company-card-header {
      display: flex;
      align-items: flex-start;
      gap: 0.75rem;
    }
    .company-icon {
      width: 44px;
      height: 44px;
      border-radius: 12px;
      background: #fef2f2;
      color: #eb5757;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 1.3rem;
      flex-shrink: 0;
    }
    .company-card-title-group {
      flex: 1;
      min-width: 0;
    }
    .company-deal-title {
      display: block;
      font-size: 1.05rem;
      color: #111827;
      font-weight: 800;
      line-height: 1.35;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .company-counterparty {
      display: block;
      color: #6b7280;
      font-size: 0.82rem;
      margin-top: 0.15rem;
    }
    .company-card-footer {
      display: flex;
      align-items: flex-end;
      justify-content: space-between;
      gap: 0.5rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;
    }
    .company-amount-block {
      display: flex;
      align-items: baseline;
      gap: 0.25rem;
    }
    .company-total {
      font-weight: 850;
      font-size: 1.25rem;
      color: #111827;
    }
    .company-currency {
      color: #6b7280;
      font-size: 0.82rem;
      font-weight: 700;
    }
    .company-date {
      color: #9ca3af;
      font-size: 0.8rem;
    }
  `],
})
export class CompanyDealsComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly deals = signal<CompanyDealSummary[]>([]);
  protected readonly isLoading = signal(true);
  protected readonly tabFilter = signal<'new' | 'active' | 'completed' | 'pending_seller'>('active');
  // Per-tab deal counts. New/active/completed come from the company home
  // aggregates ("new" is buyer-only pending); the seller pending count is
  // read from the pending+seller list total. Null until loaded, so no
  // count renders before the real numbers arrive.
  protected readonly tabCounts = signal<{
    new: number; active: number; completed: number; pending_seller: number;
  } | null>(null);
  protected readonly hasMore = signal(false);
  protected readonly tabs: ('new' | 'active' | 'completed' | 'pending_seller')[] =
    ['new', 'active', 'completed', 'pending_seller'];
  private page = 1;

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    // The home "needs attention" banner links here with ?tab=new, so the
    // deal waiting for the user is the one on screen.
    const tab = this.route.snapshot.queryParamMap.get('tab');
    if (tab === 'new' || tab === 'active' || tab === 'completed' || tab === 'pending_seller') {
      this.tabFilter.set(tab);
    }
    this.load();
    this.loadTabCounts();
  }

  protected userName(): string {
    return this.auth.currentUser()?.name ?? '';
  }

  protected tabCount(t: 'new' | 'active' | 'completed' | 'pending_seller'): number {
    return this.tabCounts()?.[t] ?? 0;
  }

  private loadTabCounts(): void {
    this.dealsService.getCompanyDealsHome().subscribe({
      next: (res) => {
        if (res.success && res.data) {
          const home = res.data;
          this.dealsService.getCompanyDeals('pending', 1, 1, undefined, 'seller').subscribe({
            next: (pending) => this.tabCounts.set({
              new: home.tabNewCount,
              active: home.tabActiveCount,
              completed: home.tabCompletedCount,
              pending_seller: pending.meta?.total ?? 0,
            }),
            error: () => this.tabCounts.set({
              new: home.tabNewCount,
              active: home.tabActiveCount,
              completed: home.tabCompletedCount,
              pending_seller: 0,
            }),
          });
        }
      },
      error: () => {},
    });
  }

  protected filterTab(tab: 'new' | 'active' | 'completed' | 'pending_seller'): void {
    this.tabFilter.set(tab);
    this.page = 1;
    this.load();
  }

  protected loadMore(): void {
    this.page += 1;
    this.load(true);
  }

  protected getStatusBadgeClass(status: string): string {
    switch (status) {
      case 'active':
      case 'completed':
        return 'badge-success';
      case 'pending':
        return 'badge-warning';
      case 'rejected':
      case 'cancelled':
        return 'badge-danger';
      default:
        return 'badge-neutral';
    }
  }

  private load(append = false): void {
    this.isLoading.set(true);
    const request = this.tabFilter() === 'pending_seller'
      ? this.dealsService.getCompanyDeals('pending', this.page, 20, undefined, 'seller')
      : this.dealsService.getCompanyDeals(undefined, this.page, 20, this.tabFilter());
    request.subscribe({
      next: (res) => {
        const items = res.data ?? [];
        this.deals.set(append ? [...this.deals(), ...items] : items);
        this.hasMore.set((res.meta?.total ?? 0) > this.deals().length);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }
}
