import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { BottomNavComponent, NavTab } from '../../core/components/bottom-nav/bottom-nav.component';
import { AuthService } from '../../core/services/auth.service';
import { DealEdit, DealSummary, DealsService, CompanyDealSummary, CompanyDealsHome, LookupItem, UserAddress, Wallet } from '../../core/services/deals.service';
import { LanguageService } from '../../core/services/language.service';
import { NotificationsService } from '../../core/services/notifications.service';

export interface DealItem {
  id: string;
  code: string;
  counterParty: string;
  counterpartyId: string | null;
  role: 'مشتري' | 'بائع';
  title: string;
  description: string;
  amount: number;
  date: string;
  status: 'pending' | 'in_progress' | 'completed' | 'declined';
  statusText: string;
  /** Countdown chip from the deal detail Badge (e.g. «متبقي 3 أيام»). The
      list endpoint does not carry it, so it is filled in from the detail
      call — see loadDealDetails(). Null when the deal has no badge. */
  badgeText: string | null;
  badgeColor: string | null;
  /** Raw API status: the display category hides 'disputed', but the card needs it to link to the dispute page. */
  rawStatus: string;
  availableActions: string[];
  pendingEdit: DealEdit | null;
  imageUrl: string | null;
  needShipping: boolean;
  shippingCompanyNameAr: string | null;
  shippingCompanyNameEn: string | null;
  shippingAddressText: string | null;
}

@Component({
  selector: 'app-home',
  standalone: true,
  imports: [RouterLink, ReactiveFormsModule, BottomNavComponent],
  template: `
    @if (authService.isAuthenticated()) {
    <div class="app-screen home-screen">
      <!-- Top Red/Coral Header Card -->
      <header class="home-header-card">
        <div class="header-top-row">
          <div class="header-greeting">
            @if (authService.isAuthenticated()) {
              <span class="welcome-text">{{ lang.t('home_welcome_back') }}</span>
              <h1 class="user-display-name">{{ authService.currentUser()?.name }}</h1>
              <div class="header-tags">
                <span class="merchant-code">{{ lang.t('home_code') }}: {{ authService.currentUser()?.code }}</span>
                @if (authService.currentUser()?.nafathVerified) {
                  <span class="nafath-badge">{{ lang.t('home_nafath_verified') }}</span>
                } @else {
                  <span class="unverified-badge">{{ lang.t('home_nafath_unverified') }}</span>
                }
              </div>
              <p class="home-tagline">{{ lang.t(authService.currentUser()?.type === 'company' ? 'home_tagline_company' : 'home_tagline_individual') }}</p>
            } @else {
              <span class="welcome-text">{{ lang.t('home_welcome_back') }}</span>
              <h1 class="user-display-name">{{ lang.t('home_guest_title') }}</h1>
              <p class="guest-desc">{{ lang.t('home_guest_desc') }}</p>
            }
          </div>

          <div class="header-actions">
            @if (authService.isAuthenticated()) {
              <button class="icon-btn" [title]="lang.t('notif_title')" (click)="openNotifications()">
                <span class="bell-icon">🔔</span>
                @if (unreadNotifications()) {
                  <span class="unread-dot"></span>
                }
              </button>
              <button (click)="lang.toggleLanguage()" class="icon-btn lang-btn" [title]="lang.otherLangLabel()">
                <span class="lang-code-text">{{ lang.currentLang() === 'ar' ? 'EN' : 'ع' }}</span>
              </button>
              <button (click)="logout()" class="icon-btn logout-btn" [title]="lang.t('profile_logout')">
                <span>🚪</span>
              </button>
            } @else {
              <div class="lang-pill" (click)="lang.toggleLanguage()" [title]="lang.otherLangLabel()">
                <span>{{ lang.langLabel() }} ˅</span>
              </div>
            }
          </div>
        </div>

        <!-- Create Deal Action Button (company users open a company deal) -->
        <div class="header-cta-wrapper">
          @if (authService.currentUser()?.type === 'company') {
            <a routerLink="/company-deals/new" class="btn-create-deal">
              <span class="plus-icon">+</span>
              <span>{{ lang.t('home_create_deal') }}</span>
            </a>
          } @else {
            <button (click)="onOpenNewDeal()" class="btn-create-deal">
              <span class="plus-icon">+</span>
              <span>{{ lang.t('home_create_deal') }}</span>
            </button>
          }
        </div>
      </header>

      <!-- Main Body Content -->
      <main class="home-content-body" [class.guest-layout]="!authService.isAuthenticated()">
        @if (showFundedBanner()) {
          <div class="funded-banner" role="status">
            <span>✓ {{ lang.t('home_funded_banner') }}</span>
            <button type="button" class="funded-banner-close" (click)="showFundedBanner.set(false)" aria-label="✕">✕</button>
          </div>
        }
        @if (!authService.isAuthenticated()) {
          <section class="guest-welcome-panel">
            <div class="guest-welcome-copy">
              <span class="guest-eyebrow">ETAMID · ESCROW</span>
              <h2>{{ lang.t('home_guest_title') }}</h2>
              <p>{{ lang.t('home_guest_desc') }}</p>
              <div class="guest-welcome-actions">
                <a routerLink="/auth/register-individual" class="guest-primary-action">{{ lang.t('welcome_create_individual') }}</a>
                <a routerLink="/auth/login" class="guest-secondary-action">{{ lang.t('welcome_login') }}</a>
              </div>
            </div>
            <div class="guest-welcome-art" aria-hidden="true">
              <div class="guest-art-orbit"></div>
              <div class="guest-art-shield">✓</div>
              <div class="guest-art-card guest-art-card-top"><span>✓</span></div>
              <div class="guest-art-card guest-art-card-bottom"><span>•••</span></div>
            </div>
          </section>
        }
        <!-- COMPANY HOME (home-company.png): company users only -->
        @if (authService.isAuthenticated() && authService.currentUser()?.type === 'company') {
          <section class="company-home-section">
            <!-- Deals that need MY action (my unsent drafts, deals waiting
                 for my accept, installments waiting for my approval). The
                 link opens the list on the "new" tab, where they sit. -->
            @if ((companyHome()?.needsAttentionCount ?? 0) > 0) {
              <a routerLink="/company-deals" [queryParams]="{ tab: 'new' }" class="company-attention-banner">
                <span>⚠️ {{ lang.t('company_home_needs_attention') }} ({{ companyHome()?.needsAttentionCount }})</span>
                <span class="company-home-view-all">{{ lang.t('company_home_view_all') }}</span>
              </a>
            }
            <div class="company-home-stats">
              <div class="company-home-stat-card company-home-stat-total">
                <span class="company-home-stat-label">{{ lang.t('company_home_total') }}</span>
                <strong class="company-home-stat-value">{{ (companyHome()?.totalEntitlements ?? 0).toLocaleString() }}</strong>
                <span class="company-home-stat-currency">{{ lang.t('home_sar') }}</span>
              </div>
              <div class="company-home-stat-card">
                <span class="company-home-stat-label">{{ lang.t('company_home_active') }}</span>
                <strong class="company-home-stat-value">{{ companyHome()?.activeDealsCount ?? 0 }}</strong>
              </div>
              <div class="company-home-stat-card">
                <span class="company-home-stat-label">{{ lang.t('company_home_upcoming') }}</span>
                <strong class="company-home-stat-value">{{ companyHome()?.upcomingInstallments?.length ?? 0 }}</strong>
              </div>
            </div>

            <div class="section-title-row">
              <h2 class="section-title">{{ lang.t('company_home_upcoming_title') }}</h2>
              <a routerLink="/company-deals" class="company-home-view-all">{{ lang.t('company_home_view_all') }}</a>
            </div>
            @if (companyHome()?.upcomingInstallments?.length) {
              <div class="company-home-upcoming">
                @for (u of companyHome()!.upcomingInstallments; track u.installmentId) {
                  <a class="company-home-upcoming-row" [routerLink]="['/company-deals', u.dealId]">
                    <div class="company-home-upcoming-info">
                      <strong>{{ u.counterpartyName }}</strong>
                      <span>📅 {{ u.dueDate }}</span>
                    </div>
                    <strong class="company-home-upcoming-amount">{{ u.amount.toLocaleString() }}</strong>
                    <span class="status-pill" [class]="companyBucketPill(u.bucket)">{{ companyBucketLabel(u.bucket) }}</span>
                  </a>
                }
              </div>
            }
          </section>
        }
        <!-- COMPANY DEALS ON HOME: a company user sees her company deals
             right here (same tabs with counts and same cards as
             /company-deals), instead of going to the companies page to find
             them. The list page stays the full view; this section is a copy
             of its tabs + cards, kept in sync manually. -->
        @if (authService.isAuthenticated() && authService.currentUser()?.type === 'company') {
          <section class="company-deals-home-section">
            <div class="section-title-row">
              <h2 class="section-title">{{ lang.t('company_title') }}</h2>
              <a routerLink="/company-deals" class="company-home-view-all">{{ lang.t('company_home_view_all') }}</a>
            </div>
            <div class="company-tabs" role="tablist">
              @for (t of companyDealTabs; track t) {
                <button
                  type="button"
                  role="tab"
                  class="company-tab"
                  [class.active]="companyDealsTab() === t"
                  [attr.aria-selected]="companyDealsTab() === t"
                  (click)="selectCompanyDealsTab(t)"
                >
                  {{ lang.t('company_tab_' + t) }}
                  @if (companyHome()) {
                    <span class="company-tab-count">{{ companyDealTabCount(t) }}</span>
                  }
                </button>
              }
            </div>
            @if (isLoadingCompanyDeals()) {
              <div class="app-card" style="padding: 2.5rem; text-align: center;">
                <p>{{ lang.t('company_loading') }}</p>
              </div>
            } @else if (!companyDeals().length) {
              <div class="app-card empty-deals-box" style="padding: 3rem 1.5rem; text-align: center;">
                <span style="font-size: 2.5rem; display: block; margin-bottom: 0.5rem;" aria-hidden="true">🏢</span>
                <h4 style="font-size: 1.1rem; color: #111827; margin-bottom: 0.35rem;">{{ lang.t('company_empty') }}</h4>
                <a routerLink="/company-deals/new" class="btn btn-black" style="margin-top: 1rem;">
                  + {{ lang.t('company_new') }}
                </a>
              </div>
            } @else {
              <div class="company-grid">
                @for (deal of companyDeals(); track deal.id) {
                  <a class="app-card company-card" [routerLink]="['/company-deals', deal.id]">
                    <div class="company-card-date">{{ deal.startDate }}</div>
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
                      <span class="badge" [class]="getCompanyStatusBadgeClass(deal.status)">
                        {{ lang.t('company_status_' + deal.status) }}
                      </span>
                    </div>
                  </a>
                }
              </div>
            }
          </section>
        }
        <!-- WALLET SECTION -->
        <section class="wallet-section" id="wallet-section">
          <div class="section-title-row">
            <h2 class="section-title">{{ lang.t('home_wallet_title') }}</h2>
            @if (authService.isAuthenticated() && wallet()?.activated) {
              <span class="status-badge active-badge">{{ lang.t('home_wallet_active') }}</span>
            } @else {
              <span class="status-badge inactive-badge">{{ lang.t('home_wallet_inactive') }}</span>
            }
            <a routerLink="/wallet" class="company-home-view-all">{{ lang.t('home_wallet_view') }}</a>
          </div>

          @if (authService.isAuthenticated() && wallet()?.activated) {
            <!-- Real Active Wallet Card -->
            <div class="wallet-card active-wallet">
              <div class="wallet-balance-row">
                <div class="balance-meta">
                  <span class="balance-label">{{ lang.t('home_available_balance') }}</span>
                  <div class="balance-value">
                    {{ availableBalance().toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) }}
                    <span class="currency">{{ lang.t('home_sar') }}</span>
                  </div>
                </div>
                <button
                  class="withdraw-pill"
                  [disabled]="availableBalance() <= 0"
                  (click)="onWithdrawClick()"
                >
                  <span>{{ lang.t('home_withdraw') }}</span>
                </button>
              </div>

              <div class="wallet-escrow-row">
                <span class="escrow-label">{{ lang.t('home_escrow_held') }}</span>
                <span class="escrow-value">
                  {{ escrowHeldBalance().toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) }} {{ lang.t('home_sar') }}
                </span>
              </div>
            </div>

            @if (showWithdrawForm()) {
              <div class="withdraw-form">
                <label>
                  <span>{{ lang.t('wallet_withdraw_amount') }}</span>
                  <input type="number" min="0.01" step="0.01"
                    [value]="withdrawAmount() ?? ''"
                    (input)="withdrawAmount.set($any($event.target).valueAsNumber || null)" />
                </label>
                @if (wallet()?.hasBankAccount && wallet()?.bankAccountMasked) {
                  <p class="withdraw-dest">{{ lang.t('wallet_withdraw_to') }} {{ wallet()!.bankAccountMasked }}</p>
                } @else {
                  <p class="withdraw-dest">{{ lang.t('wallet_withdraw_no_bank') }}</p>
                }
                @if (withdrawError()) {
                  <p class="wallet-message wallet-message-error" role="alert">{{ lang.t(withdrawError()!) }}</p>
                }
                <button type="button" class="btn btn-black" (click)="submitWithdrawal()" [disabled]="isSubmittingWithdrawal()">
                  {{ lang.t('wallet_withdraw_submit') }}
                </button>
              </div>
            }
            @if (withdrawSuccess()) {
              <p class="wallet-message wallet-message-success" role="alert">{{ lang.t('wallet_withdraw_requested') }}</p>
            }
          } @else if (authService.isAuthenticated() && wallet() === null) {
            <p>{{ lang.t('wallet_loading') }}</p>
          } @else if (authService.isAuthenticated()) {
            <!-- Locked wallet: activation card only, no balances visible -->
            <div class="wallet-card inactive-wallet-card">
              <div class="inactive-icon-row">
                <div class="inactive-shield">💳</div>
                <div class="inactive-info">
                  <h3>{{ lang.t('wallet_activate_title') }}</h3>
                  <p>{{ lang.t('wallet_activate_desc') }}</p>
                </div>
              </div>
              <button type="button" class="btn btn-black btn-sm-wallet" (click)="activateWallet()" [disabled]="isActivatingWallet()">
                {{ lang.t('wallet_activate_btn') }}
              </button>
            </div>
          } @else {
            <!-- Guest Inactive Wallet Card -->
            <div class="wallet-card inactive-wallet-card">
              <div class="inactive-icon-row">
                <div class="inactive-shield">💳</div>
                <div class="inactive-info">
                  <h3>{{ lang.t('home_inactive_wallet_title') }}</h3>
                  <p>{{ lang.t('home_inactive_wallet_desc') }}</p>
                </div>
              </div>
              <a routerLink="/auth/login" class="btn btn-black btn-sm-wallet">
                {{ lang.t('welcome_login') }}
              </a>
            </div>

            <!-- Support Card -->
            <a routerLink="/contact" class="support-card">
              <div class="support-content">
                <span class="support-icon">💬</span>
                <div>
                  <h4>{{ lang.t('home_need_help') }}</h4>
                  <p>{{ lang.t('home_need_help_desc') }}</p>
                </div>
              </div>
              <span class="support-chevron">&gt;</span>
            </a>
          }

        </section>

        <!-- DEALS SECTION: individual deals only. A company user has no
             individual deals — her deals live in the company section above
             and on /company-deals — so this section is hidden for companies
             instead of showing an empty list. -->
        @if (authService.isAuthenticated() && authService.currentUser()?.type !== 'company') {
          <section class="deals-section" id="deals-section">
            <div class="section-title-row">
              <h2 class="section-title">{{ lang.t('home_deals_title') }}</h2>
              <button
                type="button"
                class="btn btn-outline-coral"
                (click)="loadDeals()"
                [disabled]="isLoadingDeals()"
              >
                {{ lang.t(isLoadingDeals() ? 'home_deals_loading' : 'home_deals_refresh') }}
              </button>
            </div>
            @if (dealActionError()) {
              <p class="deal-load-error" role="alert">{{ lang.t(dealActionError()!) }}</p>
            }

            <!-- Real Tabs Navigation with Real Dynamic Counts -->
            <div class="deals-tabs">
              <button
                class="tab-item"
                [class.active]="selectedTab() === 'new'"
                (click)="selectedTab.set('new')"
              >
                <span>{{ lang.t('home_tab_new') }}</span>
                <span class="tab-count">{{ newDealsCount() }}</span>
              </button>
              <button
                class="tab-item"
                [class.active]="selectedTab() === 'in_progress'"
                (click)="selectedTab.set('in_progress')"
              >
                <span>{{ lang.t('home_tab_in_progress') }}</span>
                <span class="tab-count">{{ inProgressDealsCount() }}</span>
              </button>
              <button
                class="tab-item"
                [class.active]="selectedTab() === 'completed'"
                (click)="selectedTab.set('completed')"
              >
                <span>{{ lang.t('home_tab_completed') }}</span>
                <span class="tab-count">{{ completedDealsCount() }}</span>
              </button>
              <button
                class="tab-item"
                [class.active]="selectedTab() === 'declined'"
                (click)="selectedTab.set('declined')"
              >
                <span>{{ lang.t('home_tab_declined') }}</span>
                <span class="tab-count">{{ declinedDealsCount() }}</span>
              </button>
            </div>

            <!-- Real Deals List -->
            <div class="deals-list">
              @for (deal of currentTabDeals(); track deal.id) {
                <div class="deal-card">
                  <div class="deal-card-header" [routerLink]="['/deals', deal.id]" style="cursor: pointer;">
                    <div class="client-avatar">
                      {{ deal.counterParty.charAt(0) || '👤' }}
                    </div>
                    <div class="client-info">
                      <strong class="client-name">{{ deal.counterParty }}</strong>
                      <span class="deal-code" [routerLink]="['/deals', deal.id]" style="cursor: pointer;">{{ lang.t('home_deal_code') }} #{{ deal.code }}</span>
                      @if (deal.role === 'مشتري' && deal.counterpartyId) {
                        <a class="deal-store-link" [routerLink]="['/store', deal.counterpartyId]">{{ lang.t('store_view_store') }}</a>
                      }
                    </div>
                    <div class="deal-price-badge">
                      <span class="deal-amount">{{ deal.amount.toLocaleString() }}</span>
                      <span class="deal-cur">{{ lang.t('home_sar') }}</span>
                    </div>
                  </div>

                  <div class="deal-card-body" [routerLink]="['/deals', deal.id]" style="cursor: pointer;">
                    @if (deal.imageUrl) {
                      <img class="deal-image" [src]="deal.imageUrl" [alt]="deal.title" />
                    }
                    <a class="deal-title" [routerLink]="['/deals', deal.id]">{{ deal.title }}</a>
                    @if (deal.description) {
                      <p class="deal-desc">{{ deal.description }}</p>
                    }
                    <div class="deal-date-row">
                      <span class="date-tag">📅 {{ deal.date }}</span>
                      @if (deal.badgeText) {
                        <span class="countdown-chip">⏳ {{ deal.badgeText }}</span>
                      }
                      <span
                        class="status-tag"
                        [class.pending-tag]="deal.status === 'pending'"
                        [class.progress-tag]="deal.status === 'in_progress'"
                        [class.success-tag]="deal.status === 'completed'"
                        [class.declined-tag]="deal.status === 'declined'"
                      >
                        {{ deal.statusText }}
                      </span>
                    </div>
                    @if (deal.needShipping) {
                      <div class="deal-shipping-info">
                        @if (lang.isAr() ? deal.shippingCompanyNameAr : deal.shippingCompanyNameEn) {
                          <span>🚚 {{ lang.isAr() ? deal.shippingCompanyNameAr : deal.shippingCompanyNameEn }}</span>
                        }
                        @if (deal.shippingAddressText) {
                          <p>{{ lang.t('home_deal_shipping_address') }}: {{ deal.shippingAddressText }}</p>
                        }
                      </div>
                    }
                  </div>

                  <!-- Direct button to View Deal Details -->
                  <div class="deal-actions-row">
                    <a [routerLink]="['/deals', deal.id]" class="btn btn-outline-coral btn-view-deal" style="text-decoration: none; text-align: center; font-weight: 800; width: 100%;">
                      {{ lang.t('deal_detail_title') }} ‹
                    </a>
                  </div>

                  @if (deal.availableActions.includes('accept') || deal.availableActions.includes('reject')) {
                    <div class="deal-actions-row deal-accept-row">
                      @if (deal.availableActions.includes('accept')) {
                        <a
                          [routerLink]="['/deals', deal.id, 'accept']"
                          class="btn btn-black btn-deal-accept"
                          style="text-decoration: none; text-align: center; display: flex; align-items: center; justify-content: center;"
                        >
                          {{ lang.t('home_deal_accept') }}
                        </a>
                      }
                      @if (deal.availableActions.includes('reject')) {
                        <button
                          (click)="openRejectPanel(deal.id)"
                          class="btn btn-outline-coral btn-deal-decline"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t('home_deal_decline') }}
                        </button>
                      }
                    </div>
                  }
                  @if (deal.availableActions.includes('fund')) {
                    <div class="deal-actions-row">
                      @if (fakePaymentDealId() === deal.id) {
                        <button
                          (click)="completeFakePayment(deal.id)"
                          class="btn btn-black btn-deal-accept"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t(isProcessingDeal() === deal.id ? 'home_deal_funding' : 'home_deal_fake_payment') }}
                        </button>
                        <p class="fake-payment-hint">{{ lang.t('home_deal_fake_payment_notice') }}</p>
                      } @else {
                        <button
                          (click)="fundDeal(deal.id)"
                          class="btn btn-black btn-deal-accept"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t(isProcessingDeal() === deal.id ? 'home_deal_funding' : 'home_deal_fund') }}
                        </button>
                      }
                    </div>
                  }
                  @if (deal.availableActions.includes('deliver')) {
                    <div class="deal-actions-row">
                      <button
                        (click)="deliverDeal(deal.id)"
                        class="btn btn-black btn-deal-accept"
                        [disabled]="isProcessingDeal() === deal.id"
                      >
                        {{ lang.t(isProcessingDeal() === deal.id ? 'home_deal_delivering' : 'home_deal_deliver') }}
                      </button>
                    </div>
                  }
                  @if (deal.availableActions.includes('release')) {
                    <div class="deal-actions-row">
                      <button
                        (click)="releaseDeal(deal.id)"
                        class="btn btn-black btn-deal-accept"
                        [disabled]="isProcessingDeal() === deal.id"
                      >
                        {{ lang.t(isProcessingDeal() === deal.id ? 'home_deal_releasing' : 'home_deal_release') }}
                      </button>
                    </div>
                  }
                  @if (deal.pendingEdit; as edit) {
                    <div class="pending-edit-banner">
                      <strong>{{ lang.t('home_deal_pending_edit') }}</strong>
                      @if (edit.newAmount !== null) {
                        <span>{{ edit.prevAmount.toLocaleString() }} → {{ edit.newAmount.toLocaleString() }} {{ lang.t('home_sar') }}</span>
                      }
                      @if (edit.newDurationValue !== null) {
                        <span>{{ edit.prevDurationValue }} {{ edit.prevDurationUnit }} → {{ edit.newDurationValue }} {{ edit.newDurationUnit }}</span>
                      }
                      @if (edit.newDescription !== null) {
                        <span>{{ edit.prevDescription }} → {{ edit.newDescription }}</span>
                      }
                    </div>
                  }
                  @if (deal.availableActions.includes('cancel')) {
                    <div class="deal-actions-row">
                      <button
                        (click)="cancelDeal(deal.id)"
                        class="btn btn-outline-coral btn-deal-decline"
                        [disabled]="isProcessingDeal() === deal.id"
                      >
                        {{ lang.t('home_deal_cancel') }}
                      </button>
                    </div>
                  }
                  @if (deal.availableActions.includes('propose_edit')) {
                    <div class="deal-actions-row">
                      <button
                        (click)="openEditPanel(deal.id)"
                        class="btn btn-outline-coral btn-deal-decline"
                        [disabled]="isProcessingDeal() === deal.id"
                      >
                        {{ lang.t('home_deal_propose_edit') }}
                      </button>
                    </div>
                  }
                  @if (deal.availableActions.includes('approve_edit') || deal.availableActions.includes('reject_edit') || deal.availableActions.includes('cancel_edit')) {
                    <div class="deal-actions-row">
                      @if (deal.availableActions.includes('approve_edit')) {
                        <button
                          (click)="respondToEdit(deal.id, 'approve')"
                          class="btn btn-black btn-deal-accept"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t('home_deal_approve_edit') }}
                        </button>
                      }
                      @if (deal.availableActions.includes('reject_edit')) {
                        <button
                          (click)="respondToEdit(deal.id, 'reject')"
                          class="btn btn-outline-coral btn-deal-decline"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t('home_deal_reject_edit') }}
                        </button>
                      }
                      @if (deal.availableActions.includes('cancel_edit')) {
                        <button
                          (click)="respondToEdit(deal.id, 'cancel')"
                          class="btn btn-outline-coral btn-deal-decline"
                          [disabled]="isProcessingDeal() === deal.id"
                        >
                          {{ lang.t('home_deal_cancel_edit') }}
                        </button>
                      }
                    </div>
                  }
                  @if (deal.availableActions.includes('dispute')) {
                    <div class="deal-actions-row">
                      <a
                        [routerLink]="['/deals', deal.id, 'dispute', 'open']"
                        class="btn btn-outline-coral btn-deal-decline"
                      >
                        {{ lang.t('home_deal_dispute') }}
                      </a>
                    </div>
                  }
                  @if (deal.rawStatus === 'disputed') {
                    <div class="deal-actions-row">
                      <a
                        class="btn btn-black btn-deal-accept"
                        [routerLink]="['/deals', deal.id, 'dispute']"
                      >
                        {{ lang.t('home_deal_view_dispute') }}
                      </a>
                    </div>
                  }
                  @if (deal.status === 'completed') {
                    <div class="deal-actions-row">
                      <a
                        routerLink="/support/contact"
                        class="btn btn-outline-coral btn-deal-decline"
                        style="text-decoration: none; text-align: center; width: 100%; display: flex; align-items: center; justify-content: center;"
                      >
                        {{ lang.t('deal_detail_contact_support') }}
                      </a>
                    </div>
                  }
                  @if (deal.availableActions.includes('rate')) {
                    <div class="deal-actions-row">
                      <button
                        (click)="openRatePanel(deal.id)"
                        class="btn btn-black btn-deal-accept"
                        [disabled]="isProcessingDeal() === deal.id"
                      >
                        {{ lang.t('home_deal_rate') }}
                      </button>
                    </div>
                  }
                  @if (activeRateDealId() === deal.id) {
                    <div class="deal-inline-panel">
                      <form [formGroup]="rateForm" (ngSubmit)="submitRate(deal.id)">
                        <label>{{ lang.t('home_deal_rate_stars') }}</label>
                        <select formControlName="stars" class="modal-input">
                          @for (s of [1, 2, 3, 4, 5]; track s) {
                            <option [ngValue]="s">{{ s }} ★</option>
                          }
                        </select>
                        <textarea formControlName="comment" class="modal-input" rows="3" maxlength="300" [placeholder]="lang.t('home_deal_rate_comment')"></textarea>
                        <div class="deal-actions-row">
                          <button type="submit" class="btn btn-black btn-deal-accept" [disabled]="isProcessingDeal() === deal.id">{{ lang.t('home_deal_rate') }}</button>
                          <button type="button" class="btn btn-outline-coral btn-deal-decline" (click)="closePanels()">{{ lang.t('profile_cancel') }}</button>
                        </div>
                      </form>
                    </div>
                  }
                  @if (activeRejectDealId() === deal.id) {
                    <div class="deal-inline-panel">
                      @if (rejectDone()) {
                        <p class="reject-done" role="status">✓ {{ lang.t('deal_rejected_done') }}</p>
                        <div class="deal-actions-row">
                          <button type="button" class="btn btn-black btn-deal-accept" (click)="closePanels()">{{ lang.t('back') }}</button>
                        </div>
                      } @else {
                        <form [formGroup]="rejectForm" (ngSubmit)="submitReject(deal.id)">
                          <h4 class="reject-heading">{{ lang.t('home_deal_reject_reason') }}</h4>
                          <div class="reject-reasons" role="radiogroup" [attr.aria-label]="lang.t('home_deal_reject_reason')">
                            @for (reason of uniqueRejectReasons(); track reason.id) {
                              <label class="reject-reason">
                                <input
                                  type="radio"
                                  [attr.name]="'rejectReason-' + deal.id"
                                  [value]="reason.id"
                                  [checked]="rejectForm.controls.reasonId.value === reason.id"
                                  (change)="rejectForm.controls.reasonId.setValue(reason.id)"
                                />
                                <span>{{ reason.name }}</span>
                              </label>
                            }
                          </div>
                          <textarea formControlName="note" class="modal-input" rows="3" maxlength="200" [placeholder]="lang.t('home_deal_reject_note_placeholder')"></textarea>
                          <span class="char-count">{{ rejectNoteLength() }}/200</span>
                          <p class="field-hint">{{ lang.t('home_deal_reject_note') }}</p>
                          <div class="deal-actions-row">
                            <button type="submit" class="btn btn-black btn-deal-accept" [disabled]="isProcessingDeal() === deal.id">{{ lang.t('home_deal_decline') }}</button>
                            <button type="button" class="btn btn-outline-coral btn-deal-decline" (click)="closePanels()">{{ lang.t('profile_cancel') }}</button>
                          </div>
                        </form>
                      }
                    </div>
                  }
                  @if (activeEditDealId() === deal.id) {
                    <div class="deal-inline-panel">
                      <form [formGroup]="editForm" (ngSubmit)="submitEdit(deal.id)">
                        <p class="fake-payment-hint">{{ lang.t('home_deal_edit_hint') }}</p>
                        <label>{{ lang.t('home_deal_edit_amount') }}</label>
                        <input type="number" formControlName="amount" class="modal-input" min="0.01" max="10000000" step="0.01" />
                        <label>{{ lang.t('home_deal_edit_duration') }}</label>
                        <div class="duration-control" dir="ltr">
                          <input type="number" formControlName="durationValue" class="modal-input" min="1" max="365" step="1" />
                          <select formControlName="durationUnit" class="modal-input">
                            <option value="hour">{{ lang.t('deal_duration_hours') }}</option>
                            <option value="day">{{ lang.t('deal_duration_days') }}</option>
                          </select>
                        </div>
                        <label>{{ lang.t('home_deal_edit_description') }}</label>
                        <textarea formControlName="description" class="modal-input" rows="3" maxlength="200"></textarea>
                        @if (editPanelError()) {
                          <p class="error-text" role="alert">{{ lang.t(editPanelError()!) }}</p>
                        }
                        <div class="deal-actions-row">
                          <button type="submit" class="btn btn-black btn-deal-accept" [disabled]="isProcessingDeal() === deal.id">{{ lang.t('home_deal_propose_edit') }}</button>
                          <button type="button" class="btn btn-outline-coral btn-deal-decline" (click)="closePanels()">{{ lang.t('profile_cancel') }}</button>
                        </div>
                      </form>
                    </div>
                  }
                </div>
              }

              @if (isLoadingDeals() && deals().length === 0) {
                <div class="empty-deals-box" aria-live="polite">
                  <p>{{ lang.t('home_deals_loading') }}</p>
                </div>
              } @else if (dealLoadError() && deals().length === 0) {
                <div class="empty-deals-box" role="alert">
                  <h4>{{ lang.t('home_deals_load_error') }}</h4>
                  <button (click)="loadDeals()" class="btn btn-black btn-empty-cta">
                    {{ lang.t('home_deals_refresh') }}
                  </button>
                </div>
              } @else if (currentTabDeals().length === 0) {
                <div class="empty-deals-box">
                  <span class="empty-icon">📂</span>
                  <h4>{{ lang.t('home_empty_deals_title') }}</h4>
                  <p>{{ lang.t('home_empty_deals_desc') }}</p>
                  <button (click)="onOpenNewDeal()" class="btn btn-black btn-empty-cta">
                    {{ lang.t('home_open_first_deal') }}
                  </button>
                </div>
              }
            </div>
          </section>
        }
      </main>

      <!-- Bottom Navigation Bar -->
      <app-bottom-nav [activeNav]="activeNav()" (navChange)="onNavChange($event)" />
    </div>
    } @else {
      <div class="public-landing">
        <header class="landing-nav">
          <a routerLink="/home" class="landing-brand" aria-label="Etamid home">
            <img src="/logo.png" alt="اعتمد" />
          </a>
          <nav class="landing-links" aria-label="Main navigation">
            <a routerLink="/features">{{ lang.t('landing_nav_features') }}</a>
            <a routerLink="/how-it-works">{{ lang.t('landing_nav_steps') }}</a>
            <a routerLink="/about">{{ lang.t('page_about_nav') }}</a>
            <a routerLink="/pricing">{{ lang.t('page_pricing_nav') }}</a>
            <a routerLink="/faq">{{ lang.t('page_faq_nav') }}</a>
            <a routerLink="/contact">{{ lang.t('page_contact_nav') }}</a>
            <a routerLink="/terms">{{ lang.t('page_terms_nav') }}</a>
            <a routerLink="/privacy">{{ lang.t('page_privacy_nav') }}</a>
          </nav>
          <div class="landing-nav-actions">
            <button class="landing-language" type="button" (click)="lang.toggleLanguage()">{{ lang.langLabel() }} <span>⌄</span></button>
            <a routerLink="/auth/login" class="landing-login">{{ lang.t('welcome_login') }}</a>
            <a routerLink="/auth/welcome" class="landing-nav-cta">{{ lang.t('landing_nav_register') }}</a>
          </div>
        </header>

        <main>
          <section class="landing-hero">
            <div class="landing-hero-copy">
              <span class="landing-eyebrow"><i></i>{{ lang.t('landing_eyebrow') }}</span>
              <h1>{{ lang.t('landing_headline_first') }} <em>{{ lang.t('landing_headline_second') }}</em></h1>
              <p class="landing-subtitle">{{ lang.t('landing_subtitle') }}</p>
              <div class="landing-hero-actions">
                <a routerLink="/auth/welcome" class="landing-primary-action">{{ lang.t('landing_primary_cta') }} <span aria-hidden="true">←</span></a>
                <a routerLink="/auth/register-company" class="landing-secondary-action">{{ lang.t('welcome_create_company') }}</a>
              </div>
              <div class="landing-microcopy"><span>✓</span>{{ lang.t('landing_microcopy') }}</div>
            </div>

            <div class="landing-visual" aria-hidden="true">
              <div class="landing-visual-glow"></div>
              <div class="landing-visual-ring landing-visual-ring-one"></div>
              <div class="landing-visual-ring landing-visual-ring-two"></div>
              <div class="journey-card">
                <div class="journey-card-head">
                  <div><span>{{ lang.t('landing_visual_kicker') }}</span><h2>{{ lang.t('landing_visual_title') }}</h2></div>
                  <b>✓</b>
                </div>
                <div class="journey-track"><i></i><i></i><i></i></div>
                <div class="journey-row"><span class="journey-number">01</span><div><strong>{{ lang.t('landing_step_one_title') }}</strong><small>{{ lang.t('landing_step_one_desc') }}</small></div><span class="journey-check">✓</span></div>
                <div class="journey-row journey-row-active"><span class="journey-number">02</span><div><strong>{{ lang.t('landing_step_two_title') }}</strong><small>{{ lang.t('landing_visual_active') }}</small></div><span class="journey-dot"></span></div>
                <div class="journey-row journey-row-muted"><span class="journey-number">03</span><div><strong>{{ lang.t('landing_step_three_title') }}</strong><small>{{ lang.t('landing_visual_next') }}</small></div><span class="journey-empty"></span></div>
              </div>
              <div class="landing-float-chip landing-float-chip-top"><span>✓</span>{{ lang.t('landing_visual_chip_one') }}</div>
              <div class="landing-float-chip landing-float-chip-bottom"><span>↗</span>{{ lang.t('landing_visual_chip_two') }}</div>
            </div>
          </section>

          <section class="landing-features" id="features">
            <div class="landing-section-heading">
              <span>{{ lang.t('landing_features_kicker') }}</span>
              <h2>{{ lang.t('landing_features_title') }}</h2>
              <p>{{ lang.t('landing_features_desc') }}</p>
            </div>
            <div class="landing-feature-grid">
              <article class="landing-feature-card"><span class="feature-index">01</span><div class="feature-symbol">◎</div><h3>{{ lang.t('landing_feature_one_title') }}</h3><p>{{ lang.t('landing_feature_one_desc') }}</p></article>
              <article class="landing-feature-card"><span class="feature-index">02</span><div class="feature-symbol">↗</div><h3>{{ lang.t('landing_feature_two_title') }}</h3><p>{{ lang.t('landing_feature_two_desc') }}</p></article>
              <article class="landing-feature-card"><span class="feature-index">03</span><div class="feature-symbol">≋</div><h3>{{ lang.t('landing_feature_three_title') }}</h3><p>{{ lang.t('landing_feature_three_desc') }}</p></article>
            </div>
          </section>

          <section class="landing-how" id="how-it-works">
            <div class="landing-section-heading">
              <span>{{ lang.t('landing_steps_kicker') }}</span>
              <h2>{{ lang.t('landing_steps_title') }}</h2>
              <p>{{ lang.t('landing_steps_desc') }}</p>
            </div>
            <div class="landing-steps-grid">
              <article class="landing-step-card"><span>01</span><h3>{{ lang.t('landing_step_one_title') }}</h3><p>{{ lang.t('landing_step_one_desc') }}</p></article>
              <article class="landing-step-card"><span>02</span><h3>{{ lang.t('landing_step_two_title') }}</h3><p>{{ lang.t('landing_step_two_desc') }}</p></article>
              <article class="landing-step-card"><span>03</span><h3>{{ lang.t('landing_step_three_title') }}</h3><p>{{ lang.t('landing_step_three_desc') }}</p></article>
            </div>
          </section>

          <section class="landing-bottom-cta">
            <div><span>{{ lang.t('landing_bottom_kicker') }}</span><h2>{{ lang.t('landing_bottom_title') }}</h2><p>{{ lang.t('landing_bottom_desc') }}</p></div>
            <a routerLink="/auth/welcome">{{ lang.t('landing_primary_cta') }} <span aria-hidden="true">←</span></a>
          </section>
        </main>

        <footer class="landing-footer">
          <a routerLink="/home" class="landing-footer-brand"><img src="/logo.png" alt="اعتمد" /></a>
          <nav class="landing-footer-links" aria-label="Footer navigation">
            <a routerLink="/features">{{ lang.t('landing_nav_features') }}</a>
            <a routerLink="/how-it-works">{{ lang.t('landing_nav_steps') }}</a>
            <a routerLink="/about">{{ lang.t('page_about_nav') }}</a>
            <a routerLink="/pricing">{{ lang.t('page_pricing_nav') }}</a>
            <a routerLink="/faq">{{ lang.t('page_faq_nav') }}</a>
            <a routerLink="/contact">{{ lang.t('page_contact_nav') }}</a>
            <a routerLink="/terms">{{ lang.t('page_terms_nav') }}</a>
            <a routerLink="/privacy">{{ lang.t('page_privacy_nav') }}</a>
          </nav>
          <span>{{ lang.t('landing_footer_note') }}</span>
          <a routerLink="/auth/login">{{ lang.t('welcome_login') }}</a>
        </footer>
      </div>
    }
  `,
  styles: [`
    .home-screen {
      width: 100%;
      max-width: 100%;
      min-height: 100vh;
      background-color: #f8fafc;
      padding-bottom: 110px;
      position: relative;
      box-shadow: none;
      overflow-x: hidden;
    }

    .home-header-card {
      background: #eb5757;
      border-radius: 0 0 28px 28px;
      padding: clamp(1.25rem, 3vw, 2.5rem) clamp(1rem, 5vw, 4.5rem) clamp(1.5rem, 3vw, 2.25rem);
      color: #ffffff;
      box-shadow: 0 10px 25px rgba(235, 87, 87, 0.25);
    }

    .header-top-row,
    .header-cta-wrapper {
      width: 100%;
      max-width: 1480px;
      margin-inline: auto;
    }

    .header-top-row {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      margin-bottom: 1.5rem;
    }

    .header-greeting {
      .welcome-text {
        font-size: 0.85rem;
        opacity: 0.9;
        font-weight: 500;
        display: block;
      }

      .user-display-name {
        font-size: 1.4rem;
        font-weight: 800;
        margin: 0.15rem 0 0.35rem;
      }

      .guest-desc {
        font-size: 0.8rem;
        opacity: 0.9;
        margin-top: 0.2rem;
      }

      .header-tags {
        display: flex;
        gap: 0.5rem;
        align-items: center;
        margin-top: 0.25rem;

        .merchant-code {
          background: rgba(255, 255, 255, 0.2);
          padding: 2px 8px;
          border-radius: 6px;
          font-size: 0.75rem;
          font-weight: 700;
        }

        .nafath-badge {
          background: rgba(255, 255, 255, 0.25);
          padding: 2px 8px;
          border-radius: 6px;
          font-size: 0.75rem;
          font-weight: 700;
        }

        .unverified-badge {
          background: rgba(0, 0, 0, 0.2);
          padding: 2px 8px;
          border-radius: 6px;
          font-size: 0.75rem;
          font-weight: 600;
          color: #ffe4e6;
        }
      }
    }

    .header-actions {
      display: flex;
      align-items: center;
      gap: 0.5rem;

      .icon-btn {
        background: rgba(255, 255, 255, 0.2);
        border: none;
        width: 38px;
        height: 38px;
        border-radius: 50%;
        display: flex;
        align-items: center;
        justify-content: center;
        cursor: pointer;
        position: relative;
        font-size: 1.1rem;
        color: #ffffff;
        transition: background 0.2s;

        &:hover {
          background: rgba(255, 255, 255, 0.3);
        }

        .unread-dot {
          position: absolute;
          top: 6px;
          right: 6px;
          width: 8px;
          height: 8px;
          background: #ffffff;
          border-radius: 50%;
        }
      }

      .lang-btn {
        font-size: 0.8rem;
        font-weight: 800;
      }

      .logout-btn {
        font-size: 0.95rem;
      }

      .lang-pill {
        background: rgba(255, 255, 255, 0.2);
        padding: 0.35rem 0.75rem;
        border-radius: 20px;
        font-size: 0.8rem;
        font-weight: 700;
        cursor: pointer;
        user-select: none;
        transition: background 0.2s;

        &:hover {
          background: rgba(255, 255, 255, 0.3);
        }
      }
    }

    .header-cta-wrapper {
      margin-top: 0.75rem;

      .btn-create-deal {
        width: 100%;
        height: 52px;
        background: #ffffff;
        color: #eb5757;
        border: none;
        border-radius: 14px;
        font-weight: 800;
        font-size: 1.05rem;
        display: flex;
        align-items: center;
        justify-content: center;
        gap: 0.5rem;
        cursor: pointer;
        box-shadow: 0 4px 15px rgba(0, 0, 0, 0.08);
        transition: transform 0.2s, box-shadow 0.2s;

        &:hover {
          transform: translateY(-2px);
          box-shadow: 0 6px 20px rgba(0, 0, 0, 0.12);
        }

        .plus-icon {
          font-size: 1.3rem;
          line-height: 1;
        }
      }
    }

    .home-content-body {
      width: 100%;
      max-width: 1480px;
      margin-inline: auto;
      padding: clamp(1rem, 3vw, 2.5rem) clamp(1rem, 4vw, 3.5rem) 2rem;
      display: flex;
      flex-direction: column;
      gap: clamp(1.25rem, 2.5vw, 2.5rem);
    }

    .section-title-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 0.75rem;

      .section-title {
        font-size: 1.2rem;
        font-weight: 800;
        color: #111827;
      }

      .status-badge {
        font-size: 0.75rem;
        font-weight: 700;
        padding: 3px 10px;
        border-radius: 20px;
      }

      .active-badge {
        background: #ecfdf5;
        color: #059669;
        border: 1px solid #a7f3d0;
      }

      .inactive-badge {
        background: #f3f4f6;
        color: #6b7280;
        border: 1px solid #e5e7eb;
      }
    }

    .wallet-card {
      background: #ffffff;
      border-radius: 18px;
      padding: 1.25rem;
      box-shadow: 0 2px 10px rgba(0, 0, 0, 0.04);
      border: 1px solid #f1f5f9;
    }

    .active-wallet {
      .wallet-balance-row {
        display: flex;
        justify-content: space-between;
        align-items: flex-end;
        margin-bottom: 1rem;

        .balance-meta {
          .balance-label {
            font-size: 0.8rem;
            color: #6b7280;
            display: block;
          }

          .balance-value {
            font-size: 2rem;
            font-weight: 800;
            color: #111827;
            margin-top: 0.2rem;

            .currency {
              font-size: 0.95rem;
              font-weight: 600;
              color: #4b5563;
              margin-inline-start: 0.25rem;
            }
          }
        }

        .withdraw-pill {
          background: #f9fafb;
          border: 1.5px solid #e5e7eb;
          color: #111827;
          padding: 0.5rem 1rem;
          border-radius: 10px;
          font-size: 0.85rem;
          font-weight: 700;
          cursor: pointer;
          transition: background 0.2s;

          &:hover:not(:disabled) {
            background: #f3f4f6;
          }

          &:disabled {
            opacity: 0.5;
            cursor: not-allowed;
          }
        }
      }

      .wallet-escrow-row {
        display: flex;
        justify-content: space-between;
        align-items: center;
        background: #fff5f5;
        border: 1px solid #fecaca;
        padding: 0.6rem 0.85rem;
        border-radius: 10px;
        font-size: 0.8rem;

        .escrow-label {
          color: #991b1b;
        }

        .escrow-value {
          color: #eb5757;
          font-weight: 800;
        }
      }
    }

    .withdraw-form {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
      margin-top: 1rem;
      padding: 1rem;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      background: #f9fafb;

      label span {
        display: block;
        font-size: 0.85rem;
        font-weight: 700;
        margin-bottom: 0.25rem;
      }

      input {
        width: 100%;
        height: 46px;
        border: 1px solid #e5e7eb;
        border-radius: 12px;
        padding: 0 12px;
        font-size: 1rem;
        box-sizing: border-box;
      }

      .withdraw-dest {
        font-size: 0.85rem;
        color: #4b5563;
        margin: 0;
      }
    }

    .wallet-message {
      font-size: 0.85rem;
      font-weight: 700;
      margin: 0.75rem 0 0;
    }

    .wallet-message-error {
      color: #b91c1c;
    }

    .wallet-message-success {
      color: #047857;
    }

    .bank-account-block {
      margin-top: 1.5rem;

      h3 {
        font-size: 1rem;
        font-weight: 800;
        color: #111827;
        margin: 0;
      }

      p {
        font-size: 0.85rem;
        color: #6b7280;
        margin: 0.25rem 0;
      }
    }

    .bank-account-view {
      display: flex;
      align-items: center;
      gap: 0.75rem;

      .bank-logo {
        max-width: 110px;
        max-height: 44px;
        object-fit: contain;
      }

      .bank-account-info {
        flex: 1;
        min-width: 0;

        .bank-name {
          font-size: 0.95rem;
          font-weight: 800;
          color: #111827;
        }
      }

      p {
        font-size: 0.9rem;
        color: #111827;
        margin: 0.35rem 0;

        span:first-child {
          color: #6b7280;
        }
      }
    }

    .inactive-wallet-card {
      display: flex;
      flex-direction: column;
      gap: 1rem;

      .inactive-icon-row {
        display: flex;
        gap: 0.85rem;
        align-items: center;

        .inactive-shield {
          font-size: 2rem;
          background: #fff5f5;
          padding: 0.5rem;
          border-radius: 12px;
        }

        .inactive-info {
          h3 {
            font-size: 1rem;
            font-weight: 700;
            color: #111827;
          }

          p {
            font-size: 0.8rem;
            color: #6b7280;
            margin-top: 0.2rem;
            line-height: 1.4;
          }
        }
      }

      .btn-sm-wallet {
        height: 44px;
        font-size: 0.9rem;
      }
    }

    .support-card {
      background: #ffffff;
      border: 1px solid #f1f5f9;
      border-radius: 16px;
      padding: 1rem 1.25rem;
      margin-top: 0.85rem;
      display: flex;
      justify-content: space-between;
      align-items: center;
      cursor: pointer;
      text-decoration: none;
      box-shadow: 0 2px 8px rgba(0, 0, 0, 0.03);

      .support-content {
        display: flex;
        gap: 0.75rem;
        align-items: center;

        .support-icon {
          font-size: 1.5rem;
        }

        h4 {
          font-size: 0.9rem;
          font-weight: 700;
          color: #111827;
        }

        p {
          font-size: 0.75rem;
          color: #6b7280;
          margin-top: 0.15rem;
        }
      }

      .support-chevron {
        color: #9ca3af;
        font-size: 1.2rem;
      }
    }

    .deals-tabs {
      display: flex;
      gap: 0.5rem;
      border-bottom: 2px solid #e5e7eb;
      margin-bottom: 1rem;

      .tab-item {
        background: none;
        border: none;
        border-bottom: 3px solid transparent;
        margin-bottom: -2px;
        padding: 0.6rem 0.5rem;
        font-size: 0.9rem;
        font-weight: 700;
        color: #6b7280;
        cursor: pointer;
        display: flex;
        align-items: center;
        gap: 0.35rem;
        transition: all 0.2s;

        .tab-count {
          background: #f3f4f6;
          color: #4b5563;
          font-size: 0.7rem;
          padding: 1px 6px;
          border-radius: 10px;
        }

        &.active {
          color: #eb5757;
          border-bottom-color: #eb5757;

          .tab-count {
            background: #fef2f2;
            color: #eb5757;
          }
        }
      }
    }

    .home-tagline {
      margin: 0.5rem 0 0;
      font-size: 0.9rem;
      line-height: 1.7;
      opacity: 0.95;
    }

    .funded-banner {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 0.75rem;
      background: #ecfdf5;
      border: 1px solid #a7f3d0;
      color: #065f46;
      border-radius: 14px;
      padding: 0.85rem 1.1rem;
      font-weight: 800;
      font-size: 0.92rem;
      margin-bottom: 1rem;
    }

    .funded-banner-close {
      background: none;
      border: none;
      cursor: pointer;
      color: #065f46;
      font: inherit;
      font-size: 0.85rem;
      padding: 0.25rem 0.5rem;
    }

    .countdown-chip {
      background: #fef3c7;
      color: #92400e;
      padding: 2px 8px;
      border-radius: 999px;
      font-weight: 800;
      white-space: nowrap;
    }

    .deal-accept-row .btn-deal-accept,
    .deal-accept-row .btn-deal-decline {
      flex: 1;
    }

    .reject-heading {
      margin: 0;
      font-size: 1rem;
      font-weight: 850;
      color: #111827;
    }

    .reject-reasons {
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }

    .reject-reason {
      display: flex;
      align-items: center;
      gap: 0.6rem;
      padding: 0.6rem 0.75rem;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      cursor: pointer;
      font-weight: 600;
      color: #374151;
    }

    .reject-reason input {
      accent-color: #eb5757;
      width: 1.05rem;
      height: 1.05rem;
      flex-shrink: 0;
    }

    .char-count {
      font-size: 0.75rem;
      color: #9ca3af;
      align-self: flex-start;
    }

    .deal-inline-panel .field-hint {
      font-size: 0.8rem;
      color: #6b7280;
      margin: 0;
      line-height: 1.6;
    }

    .reject-done {
      margin: 0;
      padding: 0.85rem 1rem;
      border-radius: 12px;
      background: #ecfdf5;
      color: #065f46;
      font-weight: 800;
      line-height: 1.7;
    }

    .deals-list {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    @media (min-width: 1024px) {
      .deals-list {
        display: grid;
        grid-template-columns: repeat(2, minmax(0, 1fr));
        align-items: start;
      }
    }

    .deal-card {
      background: #ffffff;
      border-radius: 16px;
      padding: 1.25rem;
      border: 1px solid #e5e7eb;
      box-shadow: 0 2px 8px rgba(0, 0, 0, 0.04);
      display: flex;
      flex-direction: column;
      gap: 0.85rem;
    }

    .deal-card-header {
      display: flex;
      align-items: center;
      gap: 0.75rem;

      .client-avatar {
        width: 42px;
        height: 42px;
        background: #fef2f2;
        color: #eb5757;
        border-radius: 50%;
        display: flex;
        align-items: center;
        justify-content: center;
        font-weight: 800;
        font-size: 1.1rem;
      }

      .client-info {
        flex: 1;
        display: flex;
        flex-direction: column;

        .client-name {
          font-size: 0.95rem;
          color: #111827;
        }

        .deal-code {
          font-size: 0.75rem;
          color: #9ca3af;
        }
      }

      .deal-price-badge {
        .deal-amount {
          font-size: 1.25rem;
          font-weight: 800;
          color: #111827;
        }

        .deal-cur {
          font-size: 0.75rem;
          color: #6b7280;
          margin-inline-start: 0.2rem;
        }
      }
    }

    .deal-card-body {
      .deal-image {
        width: 100%;
        max-height: 220px;
        object-fit: cover;
        border-radius: 0.75rem;
        margin-bottom: 0.5rem;
      }

      .deal-title {
        font-size: 0.95rem;
        color: #111827;
        font-weight: 700;
        line-height: 1.4;
        text-decoration: none;
        display: block;
      }

      .deal-desc {
        font-size: 0.8rem;
        color: #6b7280;
        margin-top: 0.25rem;
      }

      .deal-date-row {
        display: flex;
        justify-content: space-between;
        align-items: center;
        flex-wrap: wrap;
        gap: 0.5rem;
        margin-top: 0.5rem;
        font-size: 0.75rem;

        .date-tag {
          color: #9ca3af;
        }

        .status-tag {
          padding: 2px 8px;
          border-radius: 6px;
          font-weight: 700;
        }

        .pending-tag {
          background: #fff7ed;
          color: #c2410c;
        }

        .progress-tag {
          background: #eff6ff;
          color: #1d4ed8;
        }

        .success-tag {
          background: #ecfdf5;
          color: #059669;
        }

        .declined-tag {
          background: #fef2f2;
          color: #b91c1c;
        }
      }
    }

    .pending-edit-banner {
      display: flex;
      flex-direction: column;
      gap: 0.2rem;
      background: #fff7ed;
      border: 1px solid #fed7aa;
      border-radius: 12px;
      padding: 0.75rem 1rem;
      font-size: 0.85rem;
      color: #7c2d12;
    }

    .deal-inline-panel {
      display: flex;
      flex-direction: column;
      gap: 0.6rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;

      label {
        font-size: 0.85rem;
        font-weight: 700;
        color: #374151;
      }

      .modal-input {
        width: 100%;
        border: 1.5px solid #e5e7eb;
        border-radius: 12px;
        padding: 0.75rem 1rem;
        font-size: 0.95rem;
        outline: none;

        &:focus {
          border-color: #eb5757;
        }
      }

      .duration-control {
        display: flex;
        gap: 0.5rem;
      }

      .error-text {
        color: #eb5757;
        font-size: 0.75rem;
        font-weight: 600;
      }

      .deal-actions-row {
        border-top: none;
        padding-top: 0;
        margin-top: 0;
      }
    }

    .deal-actions-row {
      display: flex;
      flex-wrap: wrap;
      gap: 0.75rem;
      margin-top: 0.5rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;

      .btn-deal-accept {
        flex: 1.5;
        height: 44px;
        font-size: 0.9rem;
      }

      .btn-deal-decline {
        flex: 1;
        height: 44px;
        font-size: 0.9rem;
      }

      .fake-payment-hint {
        flex-basis: 100%;
        margin: 0;
        color: #64748b;
        font-size: 0.8rem;
        line-height: 1.45;
      }
    }

    .empty-deals-box {
      text-align: center;
      padding: 2.5rem 1.5rem;
      background: #ffffff;
      border-radius: 16px;
      border: 1.5px dashed #d1d5db;

      .empty-icon {
        font-size: 2.5rem;
        display: block;
        margin-bottom: 0.5rem;
      }

      h4 {
        font-size: 1rem;
        color: #111827;
        font-weight: 700;
        margin-bottom: 0.35rem;
      }

      p {
        font-size: 0.85rem;
        color: #6b7280;
        margin-bottom: 1.25rem;
        line-height: 1.4;
      }

      .btn-empty-cta {
        padding: 0.6rem 1.25rem;
        font-size: 0.9rem;
        margin: 0 auto;
        display: inline-flex;
      }
    }

    /* Company home (home-company.png) — company accounts only */
    .company-home-section {
      display: flex;
      flex-direction: column;
      gap: 1.25rem;
      margin-bottom: 1.5rem;
    }
    .company-home-stats {
      display: grid;
      grid-template-columns: 1fr 1.35fr;
      grid-template-rows: 1fr 1fr;
      gap: 1rem;
    }
    /* Design (home-company.png): the large total card sits at the
       inline-end (left in RTL), the two small cards stack at the
       inline-start (right in RTL). Column 1 is the inline-start side in
       RTL, so the total card takes column 2 spanning both rows. */
    .company-home-stat-total {
      grid-column: 2;
      grid-row: 1 / span 2;
      justify-content: center;
    }
    .company-home-stat-total .company-home-stat-value {
      font-size: 2rem;
    }
    @media (max-width: 560px) {
      .company-home-stats {
        grid-template-columns: 1fr;
        grid-template-rows: none;
      }
      .company-home-stat-total {
        grid-column: auto;
        grid-row: auto;
      }
    }
    .company-home-stat-card {
      background: #ffffff;
      border: 1px solid #f1f5f9;
      border-radius: 18px;
      padding: 1.25rem;
      display: flex;
      flex-direction: column;
      gap: 0.35rem;
      box-shadow: 0 4px 18px rgba(17, 24, 39, 0.03);
    }
    .company-home-stat-label {
      font-size: 0.9rem;
      font-weight: 800;
      color: #111827;
    }
    .company-home-stat-value {
      font-size: 1.6rem;
      font-weight: 850;
      color: #111827;
    }
    .company-home-stat-total .company-home-stat-label {
      color: #eb5757;
    }
    .company-home-stat-currency {
      font-size: 0.85rem;
      font-weight: 700;
      color: #eb5757;
    }
    .company-home-view-all {
      font-size: 0.85rem;
      font-weight: 700;
      color: #6b7280;
      text-decoration: none;
      &:hover { color: #eb5757; }
    }
    .company-attention-banner {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 0.75rem;
      background: #fef2f2;
      border: 1px solid #fecaca;
      color: #b91c1c;
      border-radius: 14px;
      padding: 0.85rem 1.1rem;
      text-decoration: none;
      font-weight: 800;
      font-size: 0.92rem;
      &:hover { background: #fee2e2; }
    }
    /* Company deals list on home — same tabs + cards as the
       /company-deals page (copied from company-deals.component.ts). */
    .company-deals-home-section {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }
    .company-tabs {
      display: flex;
      gap: 1.5rem;
      border-bottom: 1px solid #e5e7eb;
      margin-bottom: 0.25rem;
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
    .company-card-header {
      display: flex;
      align-items: flex-start;
      gap: 0.75rem;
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
    .company-home-upcoming {
      background: #ffffff;
      border: 1px solid #f1f5f9;
      border-radius: 18px;
      padding: 0.5rem 1.25rem;
      box-shadow: 0 4px 18px rgba(17, 24, 39, 0.03);
    }
    .company-home-upcoming-row {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      padding: 0.9rem 0;
      text-decoration: none;
      color: inherit;
      &:not(:last-child) { border-bottom: 1px solid #f1f5f9; }
    }
    .company-home-upcoming-info {
      flex: 1;
      min-width: 0;
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
    }
    .company-home-upcoming-info strong {
      font-size: 0.95rem;
      color: #111827;
      font-weight: 800;
    }
    .company-home-upcoming-info span {
      font-size: 0.8rem;
      color: #9ca3af;
    }
    .company-home-upcoming-amount {
      font-size: 0.95rem;
      font-weight: 850;
      color: #111827;
      white-space: nowrap;
    }
    .status-pill {
      display: inline-flex;
      align-items: center;
      padding: 3px 9px;
      border-radius: 999px;
      font-size: 0.73rem;
      font-weight: 750;
      line-height: 1.3;
      white-space: nowrap;
    }
    .pill-paid {
      background: #ecfdf5;
      color: #10b981;
    }
    .pill-soon {
      background: #dbeafe;
      color: #1d4ed8;
    }
    .pill-upcoming {
      background: #f3f4f6;
      color: #9ca3af;
    }
    .pill-overdue {
      background: #fffbeb;
      color: #b45309;
    }

  `]
})
export class HomeComponent {
  readonly authService = inject(AuthService);
  private readonly fb = inject(FormBuilder);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly dealsApi = inject(DealsService);
  private readonly notificationsApi = inject(NotificationsService);
  readonly lang = inject(LanguageService);

  readonly selectedTab = signal<'new' | 'in_progress' | 'completed' | 'declined'>('new');
  readonly activeNav = signal<'home' | 'deals'>('home');
  readonly unreadNotifications = signal(false);
  readonly isLoadingDeals = signal(false);
  readonly isSubmittingWithdrawal = signal(false);
  readonly dealLoadError = signal(false);
  readonly isAcceptingDeal = signal<string | null>(null);
  readonly isProcessingDeal = signal<string | null>(null);
  readonly acceptAddressDealId = signal<string | null>(null);
  readonly acceptAddresses = signal<UserAddress[]>([]);
  readonly selectedAcceptAddressId = signal<number | null>(null);
  readonly isLoadingAcceptAddresses = signal(false);
  readonly fakePaymentDealId = signal<string | null>(null);
  readonly dealActionError = signal<string | null>(null);
  readonly activeRejectDealId = signal<string | null>(null);
  readonly activeRateDealId = signal<string | null>(null);
  readonly activeEditDealId = signal<string | null>(null);
  readonly rejectReasons = signal<LookupItem[]>([]);
  readonly editPanelError = signal<string | null>(null);
  /** One-line confirmation after a funding redirect lands back on home (?funded=1). */
  readonly showFundedBanner = signal(false);
  /** Deal id from ?rejectId=… (deep link from deal detail): the reject panel
      opens once the deals list has loaded. */
  readonly pendingRejectId = signal<string | null>(null);
  readonly pendingRateId = signal<string | null>(null);
  /** True after a reject succeeds, so the panel shows «تم رفض المعاملة»
      instead of closing silently. */
  readonly rejectDone = signal(false);
  /** True when the deals tab came from the URL (?tab=deals&dealsTab=…), so the
      default-tab rule must not override it. */
  private hasExplicitDealsTab = false;

  /** Reject reasons with the design's duplicate removed (same name twice —
      keep the first id). */
  readonly uniqueRejectReasons = computed(() => {
    const seen = new Set<string>();
    return this.rejectReasons().filter((reason) => {
      const name = reason.name.trim();
      if (seen.has(name)) return false;
      seen.add(name);
      return true;
    });
  });

  readonly rejectForm = this.fb.group({
    reasonId: [null as number | null, Validators.required],
    note: [''],
  });

  readonly rateForm = this.fb.group({
    stars: [5 as number, [Validators.required, Validators.min(1), Validators.max(5)]],
    comment: ['', Validators.maxLength(300)],
  });

  readonly editForm = this.fb.group({
    amount: [null as number | null, [Validators.min(0.01), Validators.max(10_000_000)]],
    durationValue: [null as number | null, [Validators.min(1), Validators.max(365)]],
    durationUnit: ['day' as 'hour' | 'day'],
    description: ['', Validators.maxLength(200)],
  });

  readonly deals = signal<DealItem[]>([]);
  readonly availableBalance = signal<number>(0.0);
  readonly escrowHeldBalance = signal<number>(0);
  readonly wallet = signal<Wallet | null>(null);
  readonly companyHome = signal<CompanyDealsHome | null>(null);
  readonly showWithdrawForm = signal(false);
  readonly withdrawAmount = signal<number | null>(null);
  readonly withdrawError = signal<string | null>(null);
  readonly withdrawSuccess = signal(false);
  readonly isActivatingWallet = signal(false);

  constructor() {
    this.route.queryParamMap.subscribe((params) => {
      const tab = params.get('tab');
      if (tab === 'profile') {
        // حسابي is its own page now — an old ?tab=profile link lands there.
        void this.router.navigate(['/profile']);
      } else if (tab === 'wallet') {
        this.onNavWallet();
      } else if (tab === 'deals') {
        // Optional sub-tab for the deals list (e.g. ?tab=deals&dealsTab=completed
        // after releasing from the deal detail page, so the released deal is visible).
        const dealsTab = params.get('dealsTab');
        if (dealsTab === 'new' || dealsTab === 'in_progress' || dealsTab === 'completed' || dealsTab === 'declined') {
          this.hasExplicitDealsTab = true;
          this.selectedTab.set(dealsTab);
        }
        this.onNavDeals();
      } else if (tab === 'home') {
        this.onNavHome();
      }
      // One-line confirmation after a funding redirect lands back on home.
      if (params.get('funded') === '1') this.showFundedBanner.set(true);
      // Deep link from deal detail: open the reject panel for this deal
      // once the deals list has loaded (see tryOpenRejectFromQuery()).
      const rejectId = params.get('rejectId');
      if (rejectId) {
        this.pendingRejectId.set(rejectId);
        this.tryOpenRejectFromQuery();
      }
      // Deep link from deal detail after a release: open the rate panel
      // for this deal once the deals list has loaded (see tryOpenRateFromQuery()).
      const rateId = params.get('rateId');
      if (rateId) {
        this.pendingRateId.set(rateId);
        this.tryOpenRateFromQuery();
      }
    });

    if (this.authService.isAuthenticated()) {
      this.authService.refreshProfile().subscribe({ error: () => {} });
      // Companies see company deals on home, not the individual list:
      // the deals section is hidden for them, so do not load it either.
      if (this.authService.currentUser()?.type !== 'company') this.loadDeals();
      this.loadWallet();
      this.loadUnreadNotifications();
      this.loadCompanyHome();
      this.loadCompanyDeals();
    }
  }

  openNotifications(): void {
    void this.router.navigate(['/notifications']);
  }

  loadUnreadNotifications(): void {
    if (!this.authService.isAuthenticated()) return;
    this.notificationsApi.getUnreadCount().subscribe({
      next: (response) => {
        if (response.success && response.data) {
          this.unreadNotifications.set(response.data.count > 0);
        }
      },
      error: () => {},
    });
  }

  /** Company home aggregates (home-company.png) — company accounts only. */
  loadCompanyHome(): void {
    if (!this.authService.isAuthenticated()) return;
    if (this.authService.currentUser()?.type !== 'company') return;
    this.dealsApi.getCompanyDealsHome().subscribe({
      next: (response) => {
        if (response.success && response.data) this.companyHome.set(response.data);
      },
      error: () => {},
    });
  }

  // Company deals shown on home (same tabs + cards as /company-deals).
  // Default tab is 'new': on home the point is the deals waiting for the
  // user (drafts, pending acceptance), not the active ones.
  protected readonly companyDealTabs: ('new' | 'active' | 'completed')[] = ['new', 'active', 'completed'];
  protected readonly companyDealsTab = signal<'new' | 'active' | 'completed'>('new');
  protected readonly companyDeals = signal<CompanyDealSummary[]>([]);
  protected readonly isLoadingCompanyDeals = signal(false);

  loadCompanyDeals(): void {
    if (!this.authService.isAuthenticated()) return;
    if (this.authService.currentUser()?.type !== 'company') return;
    this.isLoadingCompanyDeals.set(true);
    this.dealsApi.getCompanyDeals(undefined, 1, 20, this.companyDealsTab()).subscribe({
      next: (res) => {
        this.companyDeals.set(res.data ?? []);
        this.isLoadingCompanyDeals.set(false);
      },
      error: () => this.isLoadingCompanyDeals.set(false),
    });
  }

  protected selectCompanyDealsTab(tab: 'new' | 'active' | 'completed'): void {
    this.companyDealsTab.set(tab);
    this.loadCompanyDeals();
  }

  protected companyDealTabCount(t: 'new' | 'active' | 'completed'): number {
    const home = this.companyHome();
    if (!home) return 0;
    return t === 'new' ? home.tabNewCount : t === 'active' ? home.tabActiveCount : home.tabCompletedCount;
  }

  protected getCompanyStatusBadgeClass(status: string): string {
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

  protected companyBucketLabel(bucket: string): string {
    switch (bucket) {
      case 'on_time':
        return `• ${this.lang.t('company_bucket_on_time')}`;
      case 'soon':
        return `• ${this.lang.t('company_bucket_soon')}`;
      case 'upcoming':
        return `• ${this.lang.t('company_bucket_upcoming')}`;
      case 'overdue':
        return `• ${this.lang.t('company_bucket_overdue')}`;
      default:
        return `• ${this.lang.t('company_bucket_upcoming')}`;
    }
  }

  protected companyBucketPill(bucket: string): string {
    switch (bucket) {
      case 'on_time':
        return 'pill-paid';
      case 'soon':
        return 'pill-soon';
      case 'overdue':
        return 'pill-overdue';
      default:
        return 'pill-upcoming';
    }
  }

  loadWallet(): void {
    if (!this.authService.isAuthenticated()) return;
    this.dealsApi.getWallet().subscribe({
      next: (response) => {
        if (!response.success || !response.data) return;
        this.applyWallet(response.data);
      },
      error: () => {},
    });
  }

  private applyWallet(data: Wallet): void {
    this.wallet.set(data);
    this.availableBalance.set(data.availableBalance ?? 0);
    this.escrowHeldBalance.set(data.escrowHeld ?? 0);
  }

  activateWallet(): void {
    if (this.isActivatingWallet()) return;
    this.isActivatingWallet.set(true);
    this.dealsApi.activateWallet().subscribe({
      next: (response) => {
        this.isActivatingWallet.set(false);
        if (!response.success || !response.data) return;
        this.applyWallet(response.data);
      },
      error: () => {
        this.isActivatingWallet.set(false);
      },
    });
  }

  submitWithdrawal(): void {
    if (this.isSubmittingWithdrawal()) return;
    const amount = this.withdrawAmount();
    if (!amount || amount <= 0) {
      this.withdrawError.set('wallet_amount_error');
      return;
    }
    this.withdrawError.set(null);
    this.isSubmittingWithdrawal.set(true);
    const key = Date.now().toString(36) + Math.random().toString(36).slice(2);
    this.dealsApi.requestWithdrawal(amount, key).subscribe({
      next: (response) => {
        this.isSubmittingWithdrawal.set(false);
        if (!response.success || !response.data) {
          this.withdrawError.set('wallet_withdraw_error');
          return;
        }
        this.withdrawSuccess.set(true);
        this.showWithdrawForm.set(false);
        this.withdrawAmount.set(null);
      },
      error: (err: unknown) => {
        this.isSubmittingWithdrawal.set(false);
        const code = (err as { error?: { errors?: Array<{ code?: string }> } })?.error?.errors?.[0]?.code;
        this.withdrawError.set(
          code === 'WALLET_INSUFFICIENT_BALANCE'
            ? 'wallet_insufficient'
            : code === 'WALLET_BANK_ACCOUNT_REQUIRED'
              ? 'wallet_withdraw_no_bank'
              : 'wallet_withdraw_error'
        );
      },
    });
  }

  loadDeals(): void {
    if (!this.authService.isAuthenticated() || this.isLoadingDeals()) return;
    this.isLoadingDeals.set(true);
    this.dealLoadError.set(false);
    this.dealsApi.getMyDeals().subscribe({
      next: (response) => {
        this.isLoadingDeals.set(false);
        if (!response.success || !response.data) {
          this.dealLoadError.set(true);
          return;
        }
        this.deals.set(response.data.map((deal) => this.toDealItem(deal)));
        // Default tab: in_progress when the user has active deals, else new
        // — unless the tab came from the URL or the user already picked one.
        if (!this.hasExplicitDealsTab && this.selectedTab() === 'new' && this.inProgressDealsCount() > 0) {
          this.selectedTab.set('in_progress');
        }
        this.loadDealDetails();
        this.loadPendingEdits();
        this.tryOpenRejectFromQuery();
        this.tryOpenRateFromQuery();
      },
      error: () => {
        this.isLoadingDeals.set(false);
        this.dealLoadError.set(true);
      },
    });
  }

  private loadDealDetails(): void {
    // The list endpoint carries neither the description nor the Badge
    // countdown, so fetch the detail for each deal and patch them in —
    // the same per-deal pattern loadPendingEdits() already uses.
    for (const deal of this.deals()) {
      this.dealsApi.getDealDetail(Number(deal.id)).subscribe({
        next: (response) => {
          if (!response.success || !response.data) return;
          const detail = response.data;
          this.deals.update((current) =>
            current.map((d) =>
              d.id === deal.id
                ? { ...d, description: detail.description ?? '', badgeText: detail.badge?.text ?? null, badgeColor: detail.badge?.color ?? null }
                : d,
            ),
          );
        },
        error: () => {},
      });
    }
  }

  /** Opens the reject panel for the ?rejectId=… deal when it is in the
      loaded list and can be rejected; otherwise clears the pending id. */
  private tryOpenRejectFromQuery(): void {
    const pendingId = this.pendingRejectId();
    if (!pendingId || !this.deals().length) return;
    this.pendingRejectId.set(null);
    const deal = this.deals().find((d) => d.id === pendingId);
    if (!deal || !deal.availableActions.includes('reject')) return;
    this.selectedTab.set('new');
    this.openRejectPanel(pendingId);
  }

  /** Opens the rate panel for the ?rateId=… deal when it is in the
      loaded list and can be rated; otherwise clears the pending id. */
  private tryOpenRateFromQuery(): void {
    const pendingId = this.pendingRateId();
    if (!pendingId || !this.deals().length) return;
    this.pendingRateId.set(null);
    const deal = this.deals().find((d) => d.id === pendingId);
    if (!deal || !deal.availableActions.includes('rate')) return;
    this.selectedTab.set('completed');
    this.openRatePanel(pendingId);
  }

  protected rejectNoteLength(): number {
    return this.rejectForm.controls.note.value?.length ?? 0;
  }

  private loadPendingEdits(): void {
    // The list endpoint does not carry pendingEdit, so fetch the detail only
    // for deals that actually have an edit action — the rest need no extra call.
    for (const deal of this.deals()) {
      if (!deal.availableActions.some((a) => ['approve_edit', 'reject_edit', 'cancel_edit'].includes(a))) continue;
      this.dealsApi.getDealDetail(Number(deal.id)).subscribe({
        next: (response) => {
          if (!response.success || !response.data?.pendingEdit) return;
          const edit = response.data.pendingEdit;
          this.deals.update((current) => current.map((d) => (d.id === deal.id ? { ...d, pendingEdit: edit } : d)));
        },
        error: () => {},
      });
    }
  }

  private toDealItem(deal: DealSummary): DealItem {
    const displayStatus = this.displayStatus(deal.status);
    return {
      id: String(deal.id),
      code: String(deal.number),
      counterParty: deal.counterpartyName || deal.counterpartyCode,
      counterpartyId: deal.counterpartyId !== null && deal.counterpartyId !== undefined ? String(deal.counterpartyId) : null,
      role: deal.role === 'seller' ? 'بائع' : 'مشتري',
      title: deal.title,
      // The list DTO has no description — loadDealDetails() fills it in
      // from the deal detail; '' until that call returns.
      description: '',
      amount: Number(deal.amount),
      date: new Date(deal.createdAt).toLocaleDateString(this.lang.isAr() ? 'ar-SA' : 'en-US'),
      status: this.displayCategory(deal.status),
      statusText: this.lang.t(`home_deal_status_${displayStatus}`),
      badgeText: null,
      badgeColor: null,
      rawStatus: deal.status,
      availableActions: deal.availableActions ?? [],
      pendingEdit: null,
      imageUrl: deal.imageUrl ?? null,
      needShipping: deal.needShipping ?? false,
      shippingCompanyNameAr: deal.shippingCompanyNameAr ?? null,
      shippingCompanyNameEn: deal.shippingCompanyNameEn ?? null,
      shippingAddressText: deal.shippingAddressText ?? null,
    };
  }

  private displayCategory(status: string): DealItem['status'] {
    if (status === 'pending_acceptance' || status === 'awaiting_funding') return 'pending';
    if (['funded', 'in_delivery', 'inspection', 'disputed', 'refund_pending'].includes(status)) return 'in_progress';
    if (status === 'released' || status === 'refunded') return 'completed';
    return 'declined';
  }

  private displayStatus(status: string): string {
    const known = [
      'pending_acceptance', 'awaiting_funding', 'funded', 'in_delivery', 'inspection',
      'disputed', 'released', 'rejected', 'cancelled', 'expired', 'refund_pending', 'refunded',
    ];
    return known.includes(status) ? status : 'unknown';
  }

  readonly currentTabDeals = computed(() => {
    const tab = this.selectedTab();
    if (tab === 'new') {
      return this.deals().filter((d) => d.status === 'pending');
    } else if (tab === 'in_progress') {
      return this.deals().filter((d) => d.status === 'in_progress');
    } else if (tab === 'declined') {
      return this.deals().filter((d) => d.status === 'declined');
    } else {
      return this.deals().filter((d) => d.status === 'completed');
    }
  });

  readonly newDealsCount = computed(() => this.deals().filter((d) => d.status === 'pending').length);
  readonly inProgressDealsCount = computed(() => this.deals().filter((d) => d.status === 'in_progress').length);
  readonly completedDealsCount = computed(() => this.deals().filter((d) => d.status === 'completed').length);
  readonly declinedDealsCount = computed(() => this.deals().filter((d) => d.status === 'declined').length);

  onOpenNewDeal(): void {
    if (!this.authService.isAuthenticated()) {
      this.router.navigate(['/auth/login']);
    } else if (this.authService.currentUser()?.type === 'company') {
      this.router.navigate(['/company-deals/new']);
    } else {
      this.router.navigate(['/deals/new']);
    }
  }

  acceptDeal(deal: DealItem): void {
    void this.router.navigate(['/deals', deal.id, 'accept']);
  }

  confirmAcceptDeal(id: string): void {
    this.submitAccept(id);
  }

  cancelAcceptAddress(): void {
    this.acceptAddressDealId.set(null);
    this.selectedAcceptAddressId.set(null);
  }

  private preselectAcceptAddress(): void {
    const fallback = this.acceptAddresses().find((a) => a.isDefault) ?? this.acceptAddresses()[0];
    if (fallback) this.selectedAcceptAddressId.set(fallback.id);
  }

  addressLabel(address: UserAddress): string {
    const tag = address.label?.trim();
    const location = [address.city, address.district].filter(Boolean).join('، ');
    return [tag, location || address.fullText].filter(Boolean).join(' — ');
  }

  private submitAccept(id: string): void {
    if (this.isProcessingDeal()) return;
    this.isAcceptingDeal.set(id);
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.acceptDeal(Number(id)).subscribe({
      next: (response) => {
        this.isAcceptingDeal.set(null);
        this.isProcessingDeal.set(null);
        this.acceptAddressDealId.set(null);
        this.selectedAcceptAddressId.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.loadDeals();
      },
      error: () => {
        this.isAcceptingDeal.set(null);
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  fundDeal(id: string): void {
    if (this.isProcessingDeal()) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.fundDeal(Number(id)).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success || !response.data) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        if (response.data.provider?.toLowerCase() === 'fake') {
          this.fakePaymentDealId.set(id);
          return;
        }
        globalThis.location.assign(response.data.redirectUrl);
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  completeFakePayment(id: string): void {
    if (this.isProcessingDeal()) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.completeFakePayment(Number(id)).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.fakePaymentDealId.set(null);
        this.selectedTab.set('in_progress');
        this.loadDeals();
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  deliverDeal(id: string): void {
    if (this.isProcessingDeal()) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.deliverDeal(Number(id)).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.loadDeals();
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  releaseDeal(id: string): void {
    if (this.isProcessingDeal() || !globalThis.confirm(this.lang.t('home_deal_release_confirm'))) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.releaseEscrow(Number(id)).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.selectedTab.set('completed');
        this.loadDeals();
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  closePanels(): void {
    // A panel closed after a successful reject refreshes the list, so the
    // rejected deal leaves the new tab and the confirmation was seen first.
    const wasRejected = this.rejectDone();
    this.activeRejectDealId.set(null);
    this.activeRateDealId.set(null);
    this.activeEditDealId.set(null);
    this.editPanelError.set(null);
    this.rejectDone.set(false);
    if (wasRejected) this.loadDeals();
  }

  openRejectPanel(id: string): void {
    this.closePanels();
    this.rejectDone.set(false);
    this.rejectForm.reset({ reasonId: null, note: '' });
    this.activeRejectDealId.set(id);
    if (!this.rejectReasons().length) {
      this.dealsApi.getLookups('reject-reasons').subscribe({
        next: (response) => this.rejectReasons.set(response.success ? response.data ?? [] : []),
        error: () => {},
      });
    }
  }

  submitReject(id: string): void {
    if (this.isProcessingDeal() || this.rejectForm.invalid) {
      this.rejectForm.markAllAsTouched();
      return;
    }
    const value = this.rejectForm.getRawValue();
    if (value.reasonId === null) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.rejectDeal(Number(id), value.reasonId, value.note?.trim() || undefined).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        // Keep the panel open on «تم رفض المعاملة» — the list refreshes
        // only when the panel is closed (see closePanels()).
        this.rejectDone.set(true);
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  cancelDeal(id: string): void {
    if (this.isProcessingDeal() || !globalThis.confirm(this.lang.t('home_deal_cancel_confirm'))) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.cancelDeal(Number(id)).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.loadDeals();
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  openEditPanel(id: string): void {
    this.closePanels();
    this.editForm.reset({ amount: null, durationValue: null, durationUnit: 'day', description: '' });
    this.activeEditDealId.set(id);
  }

  submitEdit(id: string): void {
    if (this.isProcessingDeal()) return;
    const value = this.editForm.getRawValue();
    const hasChange =
      value.amount !== null ||
      value.durationValue !== null ||
      (value.description?.trim() ?? '') !== '';
    if (!hasChange || this.editForm.invalid) {
      this.editPanelError.set('home_deal_edit_required');
      this.editForm.markAllAsTouched();
      return;
    }
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.editPanelError.set(null);
    this.dealsApi
      .proposeEdit(Number(id), {
        amount: value.amount,
        durationValue: value.durationValue,
        durationUnit: value.durationValue !== null ? value.durationUnit : null,
        description: value.description?.trim() || null,
      })
      .subscribe({
        next: (response) => {
          this.isProcessingDeal.set(null);
          if (!response.success) {
            this.dealActionError.set('home_deal_action_error');
            return;
          }
          this.closePanels();
          this.loadDeals();
        },
        error: () => {
          this.isProcessingDeal.set(null);
          this.dealActionError.set('home_deal_action_error');
        },
      });
  }

  respondToEdit(id: string, action: 'approve' | 'reject' | 'cancel'): void {
    if (this.isProcessingDeal()) return;
    const deal = this.deals().find((d) => d.id === id);
    const run = (editId: number): void => {
      this.isProcessingDeal.set(id);
      this.dealActionError.set(null);
      const call =
        action === 'approve'
          ? this.dealsApi.approveEdit(Number(id), editId)
          : action === 'reject'
            ? this.dealsApi.rejectEdit(Number(id), editId)
            : this.dealsApi.cancelEdit(Number(id), editId);
      call.subscribe({
        next: (response) => {
          this.isProcessingDeal.set(null);
          if (!response.success) {
            this.dealActionError.set('home_deal_action_error');
            return;
          }
          this.loadDeals();
        },
        error: () => {
          this.isProcessingDeal.set(null);
          this.dealActionError.set('home_deal_action_error');
        },
      });
    };
    if (deal?.pendingEdit) {
      run(deal.pendingEdit.id);
      return;
    }
    // Edit id was not loaded yet (e.g. list was refreshed): fetch the detail first.
    this.dealsApi.getDealDetail(Number(id)).subscribe({
      next: (response) => {
        if (!response.success || !response.data?.pendingEdit) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        run(response.data.pendingEdit.id);
      },
      error: () => this.dealActionError.set('home_deal_action_error'),
    });
  }

  openRatePanel(id: string): void {
    this.closePanels();
    this.rateForm.reset({ stars: 5, comment: '' });
    this.activeRateDealId.set(id);
  }

  submitRate(id: string): void {
    if (this.isProcessingDeal() || this.rateForm.invalid) {
      this.rateForm.markAllAsTouched();
      return;
    }
    const value = this.rateForm.getRawValue();
    if (value.stars === null) return;
    this.isProcessingDeal.set(id);
    this.dealActionError.set(null);
    this.dealsApi.rateDeal(Number(id), value.stars, value.comment?.trim() || undefined).subscribe({
      next: (response) => {
        this.isProcessingDeal.set(null);
        if (!response.success) {
          this.dealActionError.set('home_deal_action_error');
          return;
        }
        this.closePanels();
        this.loadDeals();
      },
      error: () => {
        this.isProcessingDeal.set(null);
        this.dealActionError.set('home_deal_action_error');
      },
    });
  }

  onWithdrawClick(): void {
    if (this.availableBalance() <= 0) return;
    this.withdrawError.set(null);
    this.withdrawSuccess.set(false);
    this.showWithdrawForm.update((v) => !v);
  }

  logout(): void {
    this.authService.logout();
    this.router.navigate(['/auth/welcome']);
  }

  /** Bottom navigation: Home scrolls to the top, Deals scrolls to its section. */
  onNavChange(tab: NavTab): void {
    if (tab === 'home') {
      this.onNavHome();
    } else if (tab === 'deals') {
      this.onNavDeals();
    }
  }

  onNavHome(): void {
    this.activeNav.set('home');
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  onNavDeals(): void {
    this.activeNav.set('deals');
    this.scrollToSection('deals-section');
  }

  onNavWallet(): void {
    void this.router.navigate(['/wallet']);
  }

  private scrollToSection(id: string): void {
    // The section only exists once the main view re-renders, so scroll
    // after the current change-detection cycle.
    setTimeout(() => {
      document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }, 0);
  }
}
