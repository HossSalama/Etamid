import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { DealDetail, DealsService } from '../../core/services/deals.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Deal failure screen (deal failure.png): the buyer did not receive the
 * product. Read-only — it shows the deal card with the escrow-held note
 * and sends the buyer to Contact Us. No dispute button here, by design.
 * The seller is the deal counterparty (counterpartyName) and the price is
 * the deal amount; DealDetail carries no separate seller/price fields.
 */
@Component({
  selector: 'app-deal-not-received',
  standalone: true,
  imports: [RouterLink, BottomNavComponent],
  template: `
    <div class="figma-screen" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <header class="figma-top-bar">
        <button type="button" class="figma-back-btn" (click)="goBack()" [attr.aria-label]="lang.t('back')">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <polyline [attr.points]="backChevronPoints()"></polyline>
          </svg>
        </button>
        <div class="figma-top-spacer"></div>
      </header>

      <main class="figma-content">
        @if (isLoading()) {
          <p class="detail-loading" role="status">{{ lang.t('home_deals_loading') }}</p>
        } @else if (loadError() || !deal()) {
          <section class="figma-card detail-error-card">
            <p class="detail-error-text">{{ lang.t('deal_detail_load_error') }}</p>
            <button type="button" class="btn-action-outline" (click)="goBack()">{{ lang.t('back') }}</button>
          </section>
        } @else if (deal(); as d) {
          <div class="failure-seal" aria-hidden="true">
            <svg width="120" height="120" viewBox="0 0 120 120">
              <polygon
                fill="#eb5757"
                points="60.0,2.0 71.9,15.6 89.0,9.8 92.5,27.5 110.2,31.0 104.4,48.1 118.0,60.0 104.4,71.9 110.2,89.0 92.5,92.5 89.0,110.2 71.9,104.4 60.0,118.0 48.1,104.4 31.0,110.2 27.5,92.5 9.8,89.0 15.6,71.9 2.0,60.0 15.6,48.1 9.8,31.0 27.5,27.5 31.0,9.8 48.1,15.6"
              />
              <line x1="42" y1="42" x2="78" y2="78" stroke="#ffffff" stroke-width="10" stroke-linecap="round" />
              <line x1="78" y1="42" x2="42" y2="78" stroke="#ffffff" stroke-width="10" stroke-linecap="round" />
            </svg>
          </div>
          <h1 class="failure-title">{{ lang.t('deal_not_received_title') }}</h1>
          <p class="failure-desc">{{ lang.t('deal_not_received_desc') }}</p>

          <section class="figma-card deal-card">
            <div class="deal-top-row">
              <div class="deal-info">
                <span class="deal-code-pill">
                  <span class="code-number">#{{ d.number }}</span>
                  <span class="code-icon" aria-hidden="true">📄</span>
                </span>
                <h2 class="deal-title">{{ d.title }}</h2>
                <p class="deal-price">{{ d.amount.toLocaleString() }} {{ lang.t('home_sar') }}</p>
              </div>
              @if (d.imageUrl) {
                <img [src]="d.imageUrl" [alt]="d.title" class="deal-thumb" />
              } @else {
                <div class="deal-thumb-placeholder" aria-hidden="true">
                  <svg width="36" height="36" viewBox="0 0 24 24" fill="none" stroke="#9ca3af" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round">
                    <rect x="3" y="3" width="18" height="18" rx="2" ry="2" />
                    <circle cx="8.5" cy="8.5" r="1.5" />
                    <polyline points="21 15 16 10 5 21" />
                  </svg>
                </div>
              }
            </div>

            <div class="deal-seller-row">
              <div class="deal-seller-text">
                <span class="deal-seller-label">{{ lang.t('deal_not_received_seller') }}</span>
                <strong class="deal-seller-name">{{ d.counterpartyName }}</strong>
              </div>
              <span class="deal-seller-avatar" aria-hidden="true">
                <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                  <path d="M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2" />
                  <circle cx="12" cy="7" r="4" />
                </svg>
              </span>
            </div>

            <div class="deal-escrow-note">
              <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                <path d="M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z" />
                <line x1="12" y1="9" x2="12" y2="13" />
                <line x1="12" y1="17" x2="12.01" y2="17" />
              </svg>
              <span>{{ lang.t('deal_not_received_escrow_note') }}</span>
            </div>
          </section>

          <a routerLink="/support/contact" class="btn-figma-primary">
            {{ lang.t('deal_detail_contact_support') }}
          </a>
        }
      </main>

      <app-bottom-nav activeNav="home" />
    </div>
  `,
  styles: [`
    :host {
      display: block;
      background-color: #f8f9fa;
      min-height: 100vh;
      font-family: 'Cairo', system-ui, -apple-system, sans-serif;
    }

    .figma-screen {
      max-width: 720px;
      margin: 0 auto;
      min-height: 100vh;
      background-color: #f8f9fa;
      padding: 1.25rem 1rem 5rem;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
    }

    .figma-top-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin-bottom: 1.25rem;
      position: sticky;
      top: 0;
      background: #f8f9fa;
      z-index: 10;
      padding: 0.25rem 0;
    }

    .figma-back-btn {
      background: none;
      border: none;
      cursor: pointer;
      padding: 0.35rem;
      display: flex;
      align-items: center;
      justify-content: center;
      border-radius: 50%;
      color: #eb5757;

      &:hover {
        background: #fee2e2;
      }
    }

    .figma-top-spacer {
      width: 32px;
    }

    .figma-content {
      flex: 1;
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .figma-card {
      background: #ffffff;
      border-radius: 20px;
      padding: 1.15rem 1.25rem;
      border: 1px solid #f1f5f9;
      box-shadow: 0 4px 18px rgba(17, 24, 39, 0.03);
    }

    .failure-seal {
      display: flex;
      justify-content: center;
      margin-top: 1.5rem;
    }

    .failure-title {
      font-size: 1.4rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
      text-align: center;
    }

    .failure-desc {
      font-size: 0.95rem;
      color: #6b7280;
      line-height: 1.8;
      margin: 0;
      text-align: center;
    }

    .deal-card {
      display: flex;
      flex-direction: column;
      gap: 0.9rem;
    }

    .deal-top-row {
      display: flex;
      align-items: flex-start;
      gap: 1rem;
    }

    .deal-info {
      flex: 1;
      min-width: 0;
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 0.5rem;
    }

    .deal-code-pill {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      background: #ffe4e6;
      color: #eb5757;
      padding: 0.35rem 0.75rem;
      border-radius: 999px;
      font-weight: 800;
      font-size: 0.85rem;
    }

    .deal-title {
      font-size: 1.05rem;
      font-weight: 800;
      color: #111827;
      margin: 0;
      line-height: 1.4;
    }

    .deal-price {
      font-size: 1.1rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
    }

    .deal-thumb {
      width: 96px;
      height: 96px;
      border-radius: 16px;
      object-fit: cover;
      flex-shrink: 0;
    }

    .deal-thumb-placeholder {
      width: 96px;
      height: 96px;
      border-radius: 16px;
      background: #f1f5f9;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }

    .deal-seller-row {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      padding-top: 0.9rem;
      border-top: 1px solid #f1f5f9;
    }

    .deal-seller-text {
      flex: 1;
      min-width: 0;
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
    }

    .deal-seller-label {
      color: #eb5757;
      font-size: 0.8rem;
      font-weight: 800;
    }

    .deal-seller-name {
      font-size: 1rem;
      font-weight: 850;
      color: #111827;
    }

    .deal-seller-avatar {
      width: 44px;
      height: 44px;
      border-radius: 50%;
      border: 1.5px solid #eb5757;
      color: #eb5757;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }

    .deal-escrow-note {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      color: #eb5757;
      font-weight: 800;
      font-size: 0.9rem;
      line-height: 1.6;
    }

    .btn-figma-primary {
      width: 100%;
      min-height: 52px;
      background: #111827;
      color: #ffffff;
      border: none;
      border-radius: 14px;
      font-size: 1.05rem;
      font-weight: 850;
      font-family: inherit;
      cursor: pointer;
      margin-top: auto;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.15);
      display: flex;
      align-items: center;
      justify-content: center;
      text-decoration: none;
      box-sizing: border-box;

      &:hover {
        background: #000000;
      }
    }

    .detail-loading {
      color: #6b7280;
      text-align: center;
      padding: 3rem 1rem;
    }

    .detail-error-card {
      text-align: center;
      padding: 2.5rem 1.5rem;
      display: flex;
      flex-direction: column;
      gap: 1rem;
      align-items: center;
    }

    .detail-error-text {
      color: #b91c1c;
      font-weight: 700;
      margin: 0;
    }

    .btn-action-outline {
      background: #ffffff;
      color: #eb5757;
      border: 1.5px solid #eb5757;
      border-radius: 999px;
      padding: 0.6rem 1.5rem;
      font: inherit;
      font-weight: 800;
      cursor: pointer;
    }
  `],
})
export class DealNotReceivedComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly deal = signal<DealDetail | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly loadError = signal(false);

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    const id = Number(this.route.snapshot.paramMap.get('id'));
    this.dealsService.getDealDetail(id).subscribe({
      next: (res) => {
        this.deal.set(res.data ?? null);
        this.loadError.set(!res.data);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set(true);
        this.isLoading.set(false);
      },
    });
  }

  protected goBack(): void {
    if (globalThis.history && globalThis.history.length > 1) {
      globalThis.history.back();
    } else {
      void this.router.navigate(['/home']);
    }
  }

  /** Back chevron points toward the inline-start: right in RTL, left in LTR. */
  protected backChevronPoints(): string {
    return this.lang.isAr() ? '9 18 15 12 9 6' : '15 18 9 12 15 6';
  }
}
