import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DealsService, SellerReview, SellerStore } from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { AppHeaderComponent } from '../../core/components/app-header/app-header.component';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * A seller's public store page: banner, name, category, rating, successful
 * deals and visible reviews.
 */
@Component({
  selector: 'app-store-page',
  standalone: true,
  imports: [RouterLink, AppHeaderComponent, BottomNavComponent],
  template: `
    <div class="app-screen store-page">
      <app-header
        [title]="store() ? (store()!.storeName ?? store()!.sellerName) : lang.t('product_store_title')"
        [subtitle]="store()?.category ?? ''"
        backUrl="/home"
      />

      <main class="app-page-shell" style="max-width: 920px;">
        @if (isLoading()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('store_loading') }}</p>
          </div>
        } @else if (notFound()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p class="profile-message profile-error" role="alert">{{ lang.t('store_not_found') }}</p>
            <a routerLink="/home" class="btn btn-outline-coral" style="margin-top: 1rem;">{{ lang.t('back') }}</a>
          </div>
        } @else if (store(); as s) {
          <!-- Store Hero Card -->
          <section class="app-card store-hero">
            @if (s.bannerUrl) {
              <img class="store-banner" [src]="s.bannerUrl" [alt]="s.storeName ?? s.sellerName" />
            }
            <div class="store-hero-body">
              <div class="store-hero-top">
                <div class="store-hero-identity">
                  <div class="store-avatar">
                    @if (s.avatarUrl) {
                      <img [src]="s.avatarUrl" [alt]="s.storeName ?? s.sellerName" />
                    } @else {
                      <div class="store-avatar-fallback">{{ (s.storeName ?? s.sellerName).charAt(0) }}</div>
                    }
                    @if (s.nafathVerified) {
                      <span class="verified-badge" aria-label="verified">✓</span>
                    }
                  </div>
                  <div>
                    <h1 class="store-name-title">{{ s.storeName ?? s.sellerName }}</h1>
                    @if (s.storeName) {
                      <p class="store-seller">👤 {{ s.sellerName }}</p>
                    }
                  </div>
                </div>
                @if (s.sellerWhatsapp) {
                  <button type="button" class="btn-whatsapp" (click)="openWhatsApp(s.sellerWhatsapp)" [attr.aria-label]="lang.t('store_whatsapp')">
                    <svg width="22" height="22" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
                      <path d="M12.031 6.172c-3.181 0-5.767 2.586-5.768 5.766-.001 1.298.38 2.27 1.019 3.287l-.582 2.128 2.182-.573c.978.58 1.911.928 3.145.929 3.178 0 5.767-2.587 5.768-5.766.001-3.187-2.575-5.77-5.764-5.771zm3.392 8.244c-.144.405-.837.774-1.17.824-.299.045-.677.063-1.092-.069-.252-.08-.575-.187-.988-.365-1.739-.751-2.874-2.502-2.961-2.617-.087-.116-.708-.94-.708-1.793s.448-1.273.607-1.446c.159-.173.346-.217.462-.217l.332.007c.106.005.249-.04.39.298.144.347.491 1.2.534 1.287.043.087.072.188.014.304-.058.116-.087.188-.173.289l-.26.304c-.087.086-.177.18-.076.354.101.174.449.741.964 1.201.662.591 1.221.774 1.394.86.174.086.275.072.376-.043.101-.116.433-.506.549-.68.116-.173.231-.145.39-.086.159.058 1.011.477 1.184.564.173.087.289.13.332.203.043.072.043.419-.101.824z"/>
                    </svg>
                  </button>
                }
              </div>
              <div class="store-stats">
                <div class="store-stat-card">
                  <span class="store-stat-icon" aria-hidden="true">★</span>
                  <span class="store-stat-label">{{ lang.t('store_rating_overall') }}</span>
                  <strong class="store-stat-value">{{ s.ratingAvg.toFixed(1) }}</strong>
                </div>
                <div class="store-stat-card">
                  <span class="store-stat-icon" aria-hidden="true">✓</span>
                  <span class="store-stat-label">{{ lang.t('store_successful_deals') }}</span>
                  <strong class="store-stat-value">{{ s.successfulDeals }}</strong>
                </div>
              </div>
            </div>
          </section>

          <!-- Store Reviews -->
          <section class="store-reviews-section">
            <h2 class="section-title store-reviews-title">{{ lang.t('store_reviews') }}</h2>
            @if (!reviews().length) {
              <div class="app-card" style="padding: 2rem; text-align: center;">
                <p>{{ lang.t('store_no_reviews') }}</p>
              </div>
            }
            <div class="reviews-list">
              @for (review of reviews(); track review.id) {
                <article class="app-card store-review">
                  <div class="store-review-top">
                    <div class="reviewer">
                      <div class="reviewer-avatar">
                        @if (review.raterAvatarUrl) {
                          <img [src]="review.raterAvatarUrl" [alt]="review.raterName" />
                        } @else {
                          <div class="reviewer-avatar-fallback">{{ review.raterName.charAt(0) }}</div>
                        }
                        @if (review.raterVerified) {
                          <span class="verified-badge" aria-label="verified">✓</span>
                        }
                      </div>
                      <div class="reviewer-info">
                        <strong class="reviewer-name">{{ review.raterName }}</strong>
                        <small class="review-date">{{ reviewDate(review.createdAt) }}</small>
                      </div>
                    </div>
                    <span class="review-stars" [attr.aria-label]="review.stars + ' / 5'">{{ stars(review.stars) }}</span>
                  </div>
                  @if (review.comment) {
                    <p class="review-comment">{{ review.comment }}</p>
                  }
                </article>
              }
            </div>
            @if (hasMore()) {
              <div style="text-align: center; margin-top: 1rem;">
                <button type="button" class="btn btn-outline-coral" (click)="loadMore()">
                  {{ lang.t('store_load_more') }}
                </button>
              </div>
            }
          </section>
        }
      </main>

      <app-bottom-nav />
    </div>
  `,
  styles: [`
    .store-hero {
      overflow: hidden;
      padding: 0;
      background: #111827;
      color: #fff;
    }
    .store-banner {
      width: 100%;
      max-height: 240px;
      object-fit: cover;
      display: block;
    }
    .store-hero-body {
      padding: 1.5rem;
    }
    .store-hero-top {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 1rem;
    }
    .store-hero-identity {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      min-width: 0;
    }
    .store-avatar {
      position: relative;
      width: 64px;
      height: 64px;
      flex: none;
    }
    .store-avatar img,
    .store-avatar-fallback {
      width: 64px;
      height: 64px;
      border-radius: 14px;
      border: 2px solid #eb5757;
      display: block;
      object-fit: cover;
    }
    .store-avatar-fallback {
      display: flex;
      align-items: center;
      justify-content: center;
      background: #fff1f2;
      color: #eb5757;
      font-size: 1.6rem;
      font-weight: 800;
    }
    .btn-whatsapp {
      width: 40px;
      height: 40px;
      border-radius: 50%;
      background: #25d366;
      border: none;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      color: #ffffff;
      box-shadow: 0 4px 12px rgba(37, 211, 102, 0.35);
      transition: transform 0.15s ease;
      flex: none;
    }
    .btn-whatsapp:hover {
      transform: scale(1.08);
    }
    .store-name-title {
      margin: 0;
      font-size: 1.5rem;
      font-weight: 850;
      color: #f87171;
    }
    .store-seller {
      color: #d1d5db;
      margin: 0.35rem 0 0.75rem;
      font-size: 0.9rem;
    }
    .store-stats {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 0.75rem;
      margin-top: 1rem;
    }
    .store-stat-card {
      background: #ffffff;
      border: 1px solid #f1f5f9;
      border-radius: 16px;
      padding: 1rem;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 0.35rem;
      text-align: center;
    }
    .store-stat-icon {
      width: 44px;
      height: 44px;
      border-radius: 50%;
      background: #fff1f2;
      color: #eb5757;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 1.25rem;
      font-weight: 800;
    }
    .store-stat-label {
      color: #6b7280;
      font-size: 0.85rem;
      font-weight: 700;
    }
    .store-stat-value {
      color: #111827;
      font-size: 1.5rem;
      font-weight: 900;
      line-height: 1;
    }
    .section-title {
      font-size: 1.25rem;
      font-weight: 850;
      color: #111827;
      margin: 0.5rem 0 0.75rem;
    }
    .reviews-list {
      display: flex;
      flex-direction: column;
      gap: 0.85rem;
    }
    .store-reviews-title {
      color: #eb5757;
    }
    .store-review {
      padding: 1.25rem;
    }
    .store-review-top {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 1rem;
    }
    .reviewer {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      min-width: 0;
    }
    .reviewer-avatar {
      position: relative;
      width: 56px;
      height: 56px;
      flex: none;
    }
    .reviewer-avatar img,
    .reviewer-avatar-fallback {
      width: 56px;
      height: 56px;
      border-radius: 12px;
      border: 2px solid #eb5757;
      display: block;
      object-fit: cover;
    }
    .reviewer-avatar-fallback {
      display: flex;
      align-items: center;
      justify-content: center;
      background: #fff1f2;
      color: #eb5757;
      font-size: 1.4rem;
      font-weight: 800;
    }
    .verified-badge {
      position: absolute;
      bottom: -4px;
      inset-inline-start: -4px;
      width: 20px;
      height: 20px;
      border-radius: 50%;
      background: #22c55e;
      color: #fff;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 0.65rem;
      font-weight: 800;
      line-height: 1;
      border: 2px solid #fff;
    }
    .reviewer-info {
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
      min-width: 0;
    }
    .reviewer-name {
      font-size: 0.95rem;
      color: #111827;
    }
    .review-date {
      color: #6b7280;
      font-size: 0.8rem;
    }
    .review-stars {
      color: #f5b301;
      font-size: 1.05rem;
      letter-spacing: 0.1rem;
      white-space: nowrap;
    }
    .review-comment {
      color: #4b5563;
      font-size: 0.88rem;
      line-height: 1.5;
      margin: 0.75rem 0 0;
    }
  `],
})
export class StorePageComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  private readonly dealsApi = inject(DealsService);
  readonly lang = inject(LanguageService);

  readonly store = signal<SellerStore | null>(null);
  readonly reviews = signal<SellerReview[]>([]);
  readonly isLoading = signal(true);
  readonly notFound = signal(false);
  readonly hasMore = signal(false);
  private page = 1;
  private sellerId = 0;

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    const id = Number(this.route.snapshot.paramMap.get('sellerId'));
    if (!Number.isFinite(id) || id <= 0) {
      this.isLoading.set(false);
      this.notFound.set(true);
      return;
    }
    this.sellerId = id;
    this.dealsApi.getSellerStore(id).subscribe({
      next: (response) => {
        this.isLoading.set(false);
        if (!response.success || !response.data) {
          this.notFound.set(true);
          return;
        }
        this.store.set(response.data);
      },
      error: () => {
        this.isLoading.set(false);
        this.notFound.set(true);
      },
    });

    this.load();
  }

  loadMore(): void {
    this.page += 1;
    this.load();
  }

  stars(rating: number): string {
    const rounded = Math.round(rating);
    return '★'.repeat(Math.max(0, Math.min(5, rounded))) + '☆'.repeat(Math.max(0, 5 - rounded));
  }

  private load(): void {
    this.dealsApi.getSellerReviews(this.sellerId, this.page).subscribe({
      next: (response) => {
        if (!response.success || !response.data) return;
        // The reviews endpoint now returns the whole store page: the reviews
        // live under data.reviews (the store header still uses /store).
        this.reviews.update((current) => [...current, ...response.data!.reviews.items]);
        const total = response.data!.reviews.total;
        this.hasMore.set(this.reviews().length < total);
      },
      error: () => {},
    });
  }

  /**
   * The review date as the design shows it ("10 سبتمبر 2026" / "September 10,
   * 2026"): Gregorian calendar with the month name in the current language.
   * 'ar-EG-u-nu-latn' keeps the Gregorian months and the Western digits
   * (plain 'ar-EG' would render ١٠ / ٢٠٢٦, and 'ar-SA' would be Hijri).
   */
  reviewDate(iso: string): string {
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return '';
    return d.toLocaleDateString(this.lang.isAr() ? 'ar-EG-u-nu-latn' : 'en-US', { day: 'numeric', month: 'long', year: 'numeric' });
  }

  /** Opens the seller's WhatsApp chat (wa.me needs the number without '+'). */
  openWhatsApp(phone: string): void {
    const digits = phone.replace(/^\+/, '').trim();
    if (!digits) return;
    globalThis.open(`https://wa.me/${digits}`, '_blank');
  }
}
