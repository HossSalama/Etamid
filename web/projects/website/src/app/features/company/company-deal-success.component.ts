import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DealsService, CompanyDealDetail } from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Company deal success screen (deal success -company.png): shown after the
 * wizard creates a Draft. The deal is NOT submitted yet — the detail page
 * submits it, which is when the counterparty is notified.
 */
@Component({
  selector: 'app-company-deal-success',
  standalone: true,
  imports: [RouterLink, BottomNavComponent],
  template: `
    <div class="app-screen company-page">
      <main class="app-page-shell success-shell">
        @if (isLoading()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('company_loading') }}</p>
          </div>
        } @else if (!deal()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p class="company-error">{{ lang.t('company_error') }}</p>
            <a routerLink="/company-deals" class="btn btn-outline-coral" style="margin-top: 1rem;">
              {{ lang.t('back') }}
            </a>
          </div>
        } @else if (deal(); as d) {
          <div class="success-seal" aria-hidden="true">✓</div>
          <h1 class="success-title">{{ lang.t('company_success_title') }}</h1>
          <p class="success-subtitle">{{ lang.t('company_success_subtitle') }}</p>

          <section class="app-card success-card">
            <div class="success-card-head">
              <div>
                <strong class="success-company">{{ d.counterpartyName }}</strong>
                <span class="success-deal-title">{{ d.title }}</span>
              </div>
              <span class="company-code-pill">
                <span class="code-number">{{ d.number }}</span>
                <span class="code-icon" aria-hidden="true">📄</span>
              </span>
            </div>
            <div class="success-row">
              <span>{{ lang.t('company_total_field') }}:</span>
              <strong>{{ d.totalAmount.toLocaleString() }} {{ lang.t('home_sar') }}</strong>
            </div>
            <div class="success-row">
              <span>{{ lang.t('company_success_installments_count') }}:</span>
              <strong>{{ d.installments.length }} {{ lang.t('company_installments') }}</strong>
            </div>
            <div class="success-row">
              <span>{{ lang.t('company_start_field') }}:</span>
              <strong>{{ d.startDate }}</strong>
            </div>
          </section>

          <a [routerLink]="['/company-deals', d.id]" class="btn btn-black btn-lg success-btn">
            {{ lang.t('company_success_view') }}
          </a>
          <a routerLink="/home" class="btn btn-outline-coral btn-lg success-btn">
            {{ lang.t('company_success_home') }}
          </a>
        }
      </main>

      <app-bottom-nav activeNav="company" />
    </div>
  `,
  styles: [`
    .success-shell {
      display: flex;
      flex-direction: column;
      align-items: center;
      text-align: center;
      gap: 1rem;
      max-width: 560px;
      margin-inline: auto;
      padding-top: 2.5rem;
    }
    .success-seal {
      width: 120px;
      height: 120px;
      border-radius: 50%;
      background: #22c55e;
      color: #fff;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 3.5rem;
      font-weight: 800;
      clip-path: polygon(50% 0%, 61% 12%, 76% 8%, 82% 22%, 96% 30%, 93% 46%, 100% 58%, 90% 70%, 92% 85%, 77% 88%, 68% 100%, 52% 94%, 36% 100%, 27% 88%, 12% 85%, 14% 70%, 4% 58%, 11% 46%, 8% 30%, 22% 22%, 28% 8%, 43% 12%);
    }
    .success-title {
      font-size: 1.4rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
    }
    .success-subtitle {
      font-size: 0.9rem;
      color: #6b7280;
      line-height: 1.6;
      margin: 0;
    }
    .success-card {
      width: 100%;
      text-align: start;
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }
    .success-card-head {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 1rem;
      padding-bottom: 0.75rem;
      border-bottom: 1px solid #f1f5f9;
    }
    .success-company {
      display: block;
      font-size: 1.05rem;
      color: #111827;
      font-weight: 850;
    }
    .success-deal-title {
      display: block;
      font-size: 0.85rem;
      color: #6b7280;
      margin-top: 0.2rem;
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
    .success-row {
      display: flex;
      justify-content: space-between;
      gap: 1rem;
      padding: 0.55rem 0;
      border-bottom: 1px solid #f8fafc;
      font-size: 0.9rem;
    }
    .success-row:last-child { border-bottom: none; }
    .success-row span { color: #9ca3af; }
    .success-row strong { color: #111827; }
    .success-btn { width: 100%; }
  `],
})
export class CompanyDealSuccessComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly deal = signal<CompanyDealDetail | null>(null);
  protected readonly isLoading = signal(true);

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    const id = Number(this.route.snapshot.paramMap.get('id'));
    this.dealsService.getCompanyDeal(id).subscribe({
      next: (res) => {
        this.deal.set(res.data ?? null);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }
}
