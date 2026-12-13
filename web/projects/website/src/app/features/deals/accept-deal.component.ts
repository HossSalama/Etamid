import { AfterViewInit, Component, ElementRef, OnDestroy, OnInit, ViewChild, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import * as L from 'leaflet';
import { AuthService } from '../../core/services/auth.service';
import { DealDetail, DealsService, UserAddress } from '../../core/services/deals.service';
import { LanguageService } from '../../core/services/language.service';
import { AddressFormComponent } from '../../core/components/address-form/address-form.component';

@Component({
  selector: 'app-accept-deal',
  standalone: true,
  imports: [RouterLink, AddressFormComponent],
  template: `
    <div class="accept-deal-screen" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <!-- Minimalist Clean White Header with Coral Title matching Figma -->
      <header class="figma-top-bar">
        <button type="button" class="figma-back-btn" (click)="goBack()" [attr.aria-label]="lang.t('back')">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round">
            <polyline points="15 18 9 12 15 6"></polyline>
          </svg>
        </button>
        <h1 class="figma-header-title">{{ lang.t('home_deal_accept') }}</h1>
        <div class="figma-top-spacer"></div>
      </header>

      <main class="accept-content">
        @if (isLoadingDeal()) {
          <!-- Loading: no deal yet, so nothing to accept — show this instead
               of the address map and the confirm button. -->
          <div class="accept-state-card" role="status">
            <p>{{ lang.t('home_deals_loading') }}</p>
          </div>
        } @else if (dealLoadError()) {
          <!-- Load failed (or the link has no id): never render the deal
               screens, and never let the buyer accept something unseen. -->
          <div class="accept-state-card accept-error-card" role="alert">
            <p>{{ lang.t(dealLoadError()!) }}</p>
            <button type="button" class="btn-state-retry" (click)="loadDeal()">{{ lang.t('home_deals_refresh') }}</button>
            <a routerLink="/home" class="state-back-link">{{ lang.t('back') }}</a>
          </div>
        } @else if (deal()) {
        <!-- 0. Deal summary — the buyer sees exactly what they are about to
             accept BEFORE the address, the payment method and the button.
             This card did not exist before: the page loaded the deal but
             rendered none of it, so acceptance was blind. -->
        <section class="deal-summary-card">
          <div class="summary-top-row">
            <span class="summary-number">#{{ deal()!.number }}</span>
            <h2 class="summary-title">{{ deal()!.title }}</h2>
          </div>
          @if (deal()!.imageUrl) {
            <img [src]="deal()!.imageUrl" [alt]="deal()!.title" class="summary-thumb" />
          }
          <div class="summary-amount-row">
            <span class="summary-amount">{{ deal()!.amount.toLocaleString() }}</span>
            <span class="summary-currency">{{ lang.t('home_sar') }}</span>
          </div>
          <dl class="summary-rows">
            <div class="summary-row">
              <dt>{{ lang.t('deal_detail_created') }}</dt>
              <dd>{{ formatCreatedDate() }}</dd>
            </div>
            <div class="summary-row">
              <dt>{{ lang.t('open_dispute_seller') }}</dt>
              <dd>{{ deal()!.counterpartyName }} @if (deal()!.counterpartyCode) { <span class="summary-code">({{ deal()!.counterpartyCode }})</span> }</dd>
            </div>
            <div class="summary-row">
              <dt>{{ lang.t('deal_detail_duration') }}</dt>
              <dd>{{ deal()!.durationValue }} {{ deal()!.durationUnit === 'hour' ? lang.t('deal_detail_unit_hour') : lang.t('deal_detail_unit_day') }}</dd>
            </div>
            @if (deal()!.needShipping && shippingCompanyName()) {
              <div class="summary-row">
                <dt>{{ lang.t('deal_detail_shipping_company') }}</dt>
                <dd>{{ shippingCompanyName() }}</dd>
              </div>
            }
            @if (deal()!.feeAmount !== null && deal()!.feeAmount !== undefined) {
              <div class="summary-row">
                <dt>{{ lang.t('deal_detail_fee') }}</dt>
                <dd>{{ (deal()!.feeAmount ?? 0).toLocaleString() }} {{ lang.t('home_sar') }}</dd>
              </div>
            }
            @if (deal()!.sellerNetAmount !== null && deal()!.sellerNetAmount !== undefined) {
              <div class="summary-row">
                <dt>{{ lang.t('deal_detail_seller_receives') }}</dt>
                <dd>{{ (deal()!.sellerNetAmount ?? 0).toLocaleString() }} {{ lang.t('home_sar') }}</dd>
              </div>
            }
          </dl>
          @if (deal()!.counterpartyWhatsapp) {
            <div class="summary-actions">
              <button type="button" class="btn-whatsapp" (click)="openWhatsApp()" [attr.aria-label]="lang.t('support_contact_whatsapp_btn')">
                <svg width="22" height="22" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
                  <path d="M12.031 6.172c-3.181 0-5.767 2.586-5.768 5.766-.001 1.298.38 2.27 1.019 3.287l-.582 2.128 2.182-.573c.978.58 1.911.928 3.145.929 3.178 0 5.767-2.587 5.768-5.766.001-3.187-2.575-5.77-5.764-5.771zm3.392 8.244c-.144.405-.837.774-1.17.824-.299.045-.677.063-1.092-.069-.252-.08-.575-.187-.988-.365-1.739-.751-2.874-2.502-2.961-2.617-.087-.116-.708-.94-.708-1.793s.448-1.273.607-1.446c.159-.173.346-.217.462-.217l.332.007c.106.005.249-.04.39.298.144.347.491 1.2.534 1.287.043.087.072.188.014.304-.058.116-.087.188-.173.289l-.26.304c-.087.086-.177.18-.076.354.101.174.449.741.964 1.201.662.591 1.221.774 1.394.86.174.086.275.072.376-.043.101-.116.433-.506.549-.68.116-.173.231-.145.39-.086.159.058 1.011.477 1.184.564.173.087.289.13.332.203.043.072.043.419-.101.824z"/>
                </svg>
              </button>
            </div>
          }
          @if (deal()!.description) {
            <p class="summary-desc">{{ deal()!.description }}</p>
          }
        </section>

        <!-- 1. Map & Delivery Address Card -->
        <section class="map-address-card">
          <!-- Live Leaflet map in the exact spot the decorative picture used
               to take: it shows the selected address's pin, and tapping it
               picks the location for a new address (the form below opens
               prefilled with that location). -->
          <div class="accept-map-box">
            <div #acceptMapEl [id]="acceptMapId" class="accept-map"></div>
            <button type="button" class="accept-map-locate-btn" (click)="locateOnAcceptMap()" [disabled]="isLocating()">
              {{ isLocating() ? lang.t('addresses_locating') : lang.t('addresses_my_location') }}
            </button>
          </div>

          <!-- Address Details row matching Figma -->
          <div class="address-details-box">
            <p class="accept-map-hint">{{ lang.t('addresses_accept_map_hint') }}</p>
            @if (acceptMapStatus()) {
              <p class="accept-map-status" role="status">{{ lang.t(acceptMapStatus()!) }}</p>
            }
            <div class="address-main-info">
              <div class="address-text-col">
                <p class="address-primary-text">{{ currentAddressText() }}</p>
              </div>
              <div class="pin-icon-wrapper" aria-hidden="true">
                <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round">
                  <path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z"></path>
                  <circle cx="12" cy="10" r="3"></circle>
                </svg>
              </div>
            </div>

            <button
              type="button"
              class="btn-change-address"
              (click)="toggleAddressSelector()"
              [disabled]="!addressesLoaded() || isProcessing() || walletChecking() || addressFrozen()"
            >
              {{ lang.t('accept_deal_change') }}
            </button>

            @if (showAddressList()) {
              <div class="address-picker-dropdown">
                <div class="picker-header">
                  <span>{{ lang.t('accept_deal_select_address') }}</span>
                </div>
                @for (addr of addresses(); track addr.id) {
                  <button type="button" class="addr-select-item" [class.selected]="addr.id === selectedAddressId()" (click)="selectAddress(addr)">
                    <strong>{{ addr.label || addr.city }}</strong>
                    <small>{{ addr.fullText }}</small>
                  </button>
                }
                @if (addresses().length < 10) {
                  <button type="button" class="addr-add-item" (click)="openAddAddress()">
                    {{ lang.t('addresses_add') }}
                  </button>
                }
              </div>
            }
          </div>
        </section>

        <!-- Add-address form, reached through «تغيير» (or the map pin) —
             it is never shown by default on the accept screen. -->
        @if (showAddAddress()) {
          <section class="add-address-card">
            <app-address-form
              [address]="null"
              [initialLocation]="pendingLocation()"
              [showMap]="false"
              (saved)="onAddressSaved($event)"
              (cancelled)="onAddressCancelled()"
              (pinCleared)="onPinCleared()"
            />
          </section>
        }

        <!-- 2. Payment Method Section ("طريقة الدفع") -->
        <section class="payment-methods-section">
          <h2 class="payment-section-title">{{ lang.t('deal_detail_payment_method') }}</h2>

          <div class="payment-options-grid">
            <!-- 1. Apple Pay Button (Full width) -->
            <button
              type="button"
              class="payment-option-card apple-pay-card"
              [class.active-payment]="selectedMethod() === 'apple_pay'"
              [disabled]="isProcessing() || walletChecking() || addressRequiredMissing()"
              (click)="onSelectMethod('apple_pay')"
            >
              <!-- Official Apple Pay SVG Mark -->
              <svg width="60" height="26" viewBox="0 0 60 26" fill="none">
                <!-- Apple Icon -->
                <path d="M12.98 12.82c-.01-2.07 1.69-3.07 1.77-3.12-0.97-1.4-2.48-1.59-3.01-1.61-1.28-.13-2.51.75-3.16.75-.66 0-1.66-.73-2.73-.71-1.4.02-2.7 0.82-3.42 2.07-1.46 2.53-.37 6.27 1.04 8.31.69.99 1.51 2.1 2.59 2.06 1.04-.04 1.43-.67 2.68-.67 1.25 0 1.61.67 2.69.65 1.11-.02 1.81-1 2.49-1.99.79-1.14 1.11-2.25 1.13-2.31-.02-.01-2.06-.8-2.07-3.43z" fill="#000" />
                <path d="M11.23 6.6c.57-.69.96-1.66.85-2.6-.82.03-1.82.55-2.4 1.23-.52.59-.97 1.57-.85 2.49.92.07 1.83-.43 2.4-1.12z" fill="#000" />
                <!-- Pay Text -->
                <path d="M22.5 8.2h3.9c2.4 0 3.9 1.5 3.9 3.8 0 2.4-1.5 3.9-4 3.9h-2.1v4.8h-1.7V8.2zm3.8 6.1c1.4 0 2.2-.8 2.2-2.3 0-1.4-.8-2.3-2.2-2.3h-2.1v4.6h2.1z" fill="#000" />
                <path d="M36.7 13.9c0-1.3-.9-2.1-2.3-2.1-1.3 0-2.3.8-2.4 2.1h4.7zm-4.7 1.3c.1 1.4 1.1 2.2 2.5 2.2 1 0 1.8-.4 2.2-1.2h1.6c-.6 1.6-2 2.5-3.8 2.5-2.4 0-4.1-1.7-4.1-4.2s1.7-4.2 4-4.2c2.4 0 3.9 1.7 3.9 4.1v.8h-6.3z" fill="#000" />
                <path d="M41.8 17.5l-3.3-8.8h1.8l2.4 6.7 2.3-6.7h1.8l-4 9.9c-.6 1.4-1.3 1.9-2.6 1.9-.3 0-.6 0-.8-.1v-1.4c.2 0 .4.1.6.1.7 0 1.2-.3 1.8-1.6z" fill="#000" />
              </svg>
            </button>

            <!-- 2. Two Columns: Mada & Wallet -->
            <div class="two-payment-row">
              <!-- Mada Button -->
              <button
                type="button"
                class="payment-option-card"
                [class.active-payment]="selectedMethod() === 'mada'"
                [disabled]="isProcessing() || walletChecking() || addressRequiredMissing()"
                (click)="onSelectMethod('mada')"
              >
                <!-- Official Mada Logo SVG -->
                <svg width="68" height="24" viewBox="0 0 68 24" fill="none">
                  <!-- Green & Blue Bars -->
                  <rect x="0" y="2" width="28" height="9" rx="4.5" fill="#007a3d" />
                  <rect x="0" y="13" width="28" height="9" rx="4.5" fill="#78be20" />
                  <!-- Mada Text in Arabic / English -->
                  <text x="34" y="11" font-family="'Cairo', sans-serif" font-size="10" font-weight="850" fill="#0f172a">مدى</text>
                  <text x="34" y="21" font-family="'Cairo', sans-serif" font-size="9" font-weight="800" fill="#0f172a">mada</text>
                </svg>
              </button>

              <!-- Wallet Button (Etamid Wallet) -->
              <button
                type="button"
                class="payment-option-card wallet-option-card"
                [class.active-payment]="selectedMethod() === 'wallet'"
                [disabled]="isProcessing() || walletChecking() || addressRequiredMissing()"
                (click)="onSelectMethod('wallet')"
              >
                <!-- Teal/Cyan Wallet SVG matching Figma Image 3 -->
                <svg width="34" height="28" viewBox="0 0 34 28" fill="none">
                  <rect x="2" y="3" width="28" height="22" rx="6" fill="#00c48c" />
                  <rect x="18" y="9" width="14" height="10" rx="3.5" fill="#f59e0b" />
                  <circle cx="23" cy="14" r="2" fill="#ffffff" />
                </svg>
              </button>
            </div>
          </div>

          <!-- Wallet balance check: while it runs, the page only says it is
               checking — the balance verdict comes from completeAcceptWith. -->
          @if (addressRequiredMissing()) {
            <p class="wallet-status" role="status">{{ lang.t('accept_deal_address_required') }}</p>
          }
          @if (walletChecking()) {
            <p class="wallet-status" role="status">{{ lang.t('accept_deal_wallet_checking') }}</p>
          }
          @if (isProcessing()) {
            <p class="wallet-status" role="status">{{ lang.t('accept_deal_processing') }}</p>
          }
        </section>

        <!-- No confirm button: choosing a payment method above completes
             acceptance and funding in the same step. -->
        <div class="bottom-action-container">
          <button
            type="button"
            class="btn-reject-outline"
            [disabled]="isProcessing() || walletChecking()"
            (click)="goToReject()"
          >
            {{ lang.t('deal_detail_reject') }}
          </button>
        </div>

        @if (actionError()) {
          <div class="error-toast" role="alert">
            ⚠️ {{ lang.t(actionError()!) }}
          </div>
        }
        }
      </main>
    </div>
  `,
  styles: [`
    .accept-deal-screen {
      width: 100%;
      max-width: 680px;
      margin: 0 auto;
      min-height: 100vh;
      background-color: #f8f9fa;
      padding-bottom: 5rem;
      position: relative;
      font-family: 'Cairo', -apple-system, BlinkMacSystemFont, sans-serif;
    }

    /* Top Bar matching Figma: clean white, coral title & back button */
    .figma-top-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 1rem 1.25rem;
      background: #ffffff;
      border-bottom: 1px solid #f1f5f9;
      position: sticky;
      top: 0;
      z-index: 50;
    }

    .figma-back-btn {
      background: none;
      border: none;
      cursor: pointer;
      padding: 0.35rem;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      color: #eb5757;
      transition: transform 0.15s ease;

      &:active {
        transform: scale(0.92);
      }
    }

    

    .figma-header-title {
      font-size: 1.25rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
      text-align: center;
      flex: 1;
    }

    .figma-top-spacer {
      width: 28px;
    }

    /* Content Area */
    .accept-content {
      width: 100%;
      padding: 1.25rem 1rem;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 1.5rem;
    }

    /* 1. Map & Address Card */
    .map-address-card {
      background: #ffffff;
      border-radius: 22px;
      overflow: hidden;
      border: 1px solid #e5e7eb;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.04);
    }

    /* Live map (same 160px spot the decorative picture used to take). */
    .accept-map-box {
      width: 100%;
      height: 160px;
      position: relative;
      background: #f1f5f9;
      overflow: hidden;
    }

    .accept-map {
      width: 100%;
      height: 100%;
      z-index: 0;
    }

    .accept-map-locate-btn {
      position: absolute;
      top: 10px;
      right: 10px;
      z-index: 10;
      background: #ffffff;
      border: 1px solid #e5e7eb;
      border-radius: 10px;
      padding: 0.45rem 0.7rem;
      font-family: inherit;
      font-size: 0.8rem;
      font-weight: 800;
      color: #111827;
      cursor: pointer;
      box-shadow: 0 2px 8px rgba(17, 24, 39, 0.12);

      &:disabled {
        opacity: 0.6;
        cursor: default;
      }
    }

    .accept-map-hint {
      margin: 0;
      font-size: 0.8rem;
      font-weight: 600;
      color: #6b7280;
    }

    .accept-map-status {
      margin: 0;
      font-size: 0.8rem;
      font-weight: 700;
      color: #b91c1c;
    }

    .address-details-box {
      padding: 1.15rem 1.25rem;
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
      position: relative;
    }

    .address-main-info {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: 0.75rem;
    }

    .address-text-col {
      flex: 1;
      min-width: 0;
    }

    .address-primary-text {
      color: #111827;
      font-size: 0.85rem;
      font-weight: 700;
      line-height: 1.5;
      margin: 0;
      direction: ltr;
      text-align: start;
      overflow-wrap: anywhere;
    }

    .pin-icon-wrapper {
      flex-shrink: 0;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding-top: 0.15rem;
    }

    .btn-change-address {
      align-self: flex-start;
      background: none;
      border: none;
      color: #eb5757;
      font-size: 0.88rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;
      padding: 0;
      margin-top: 0.25rem;
      transition: opacity 0.2s;

      &:hover {
        opacity: 0.8;
      }
    }

    /* Address Picker Dropdown */
    .address-picker-dropdown {
      margin-top: 0.75rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }

    .picker-header {
      display: flex;
      justify-content: space-between;
      font-size: 0.8rem;
      font-weight: 700;
      color: #6b7280;
    }

    .addr-select-item {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 0.15rem;
      padding: 0.5rem 0.75rem;
      border: 1px solid #e5e7eb;
      border-radius: 10px;
      background: #fafafa;
      cursor: pointer;
      text-align: start;
      font-family: inherit;

      &.selected {
        border-color: #eb5757;
        background: #fff5f5;
      }
    }

    .addr-add-item {
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 0.6rem 0.75rem;
      border: 1px dashed #eb5757;
      border-radius: 10px;
      background: #fff;
      color: #eb5757;
      font-size: 0.85rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;
    }

    /* Inline add-address form (same shared form as /addresses). */
    .add-address-card {
      background: #ffffff;
      border-radius: 22px;
      border: 1px solid #e5e7eb;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.04);
      padding: 1.15rem 1.25rem;
    }

    /* 2. Payment Methods Section */
    .payment-methods-section {
      display: flex;
      flex-direction: column;
      gap: 0.85rem;
    }

    .payment-section-title {
      font-size: 1.05rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
    }

    .payment-options-grid {
      display: flex;
      flex-direction: column;
      gap: 0.85rem;
    }

    .payment-option-card {
      background: #ffffff;
      border: 1.5px solid #e5e7eb;
      border-radius: 14px;
      height: 52px;
      display: flex;
      align-items: center;
      justify-content: center;
      cursor: pointer;
      transition: border-color 0.2s, box-shadow 0.2s, transform 0.15s ease;

      &:hover {
        border-color: #cbd5e1;
      }

      &.active-payment {
        border-color: #eb5757;
        box-shadow: 0 0 0 2px rgba(235, 87, 87, 0.2);
      }

      &:active:not(:disabled) {
        transform: scale(0.99);
      }

      &:disabled {
        opacity: 0.55;
        cursor: not-allowed;
      }
    }

    .apple-pay-card {
      width: 100%;
    }

    .two-payment-row {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 0.85rem;
    }

    /* Bottom reject action */
    .bottom-action-container {
      margin-top: 1rem;
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }

    .btn-reject-outline {
      width: 100%;
      height: 48px;
      background: transparent;
      color: #eb5757;
      border: 1.5px solid #eb5757;
      border-radius: 14px;
      font-size: 0.95rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;

      &:hover:not(:disabled) {
        background: #fee2e2;
      }

      &:disabled {
        opacity: 0.5;
        cursor: not-allowed;
      }
    }

    /* WhatsApp button beside the seller (counterparty number from the API). */
    .summary-actions {
      display: flex;
      justify-content: flex-start;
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

      &:hover {
        transform: scale(1.08);
      }
    }

    .error-toast {
      background: #fef2f2;
      color: #b91c1c;
      padding: 0.75rem 1rem;
      border-radius: 12px;
      font-size: 0.85rem;
      font-weight: 700;
      text-align: center;
    }

    /* Wallet: checking state while the balance is being read. */
    .wallet-status {
      margin: 0;
      font-size: 0.85rem;
      font-weight: 700;
      color: #6b7280;
      text-align: center;
    }

    /* 0. Deal summary card (new) */
    .deal-summary-card {
      background: #ffffff;
      border-radius: 22px;
      border: 1px solid #e5e7eb;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.04);
      padding: 1.15rem 1.25rem;
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }

    .summary-top-row {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 0.35rem;
    }

    .summary-number {
      display: inline-flex;
      background: #ffe4e6;
      color: #eb5757;
      padding: 0.2rem 0.65rem;
      border-radius: 999px;
      font-weight: 800;
      font-size: 0.8rem;
      direction: ltr;
    }

    .summary-title {
      font-size: 1.15rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
      line-height: 1.35;
    }

    .summary-thumb {
      width: 100%;
      max-height: 180px;
      object-fit: cover;
      border-radius: 14px;
    }

    .summary-amount-row {
      display: inline-flex;
      align-items: baseline;
      gap: 0.25rem;
      color: #eb5757;
      font-weight: 850;
      font-size: 1.35rem;
    }

    .summary-amount {
      direction: ltr;
    }

    .summary-currency {
      font-size: 0.95rem;
      font-weight: 750;
    }

    .summary-rows {
      margin: 0;
      display: flex;
      flex-direction: column;
    }

    .summary-row {
      display: flex;
      justify-content: space-between;
      align-items: baseline;
      gap: 1rem;
      padding: 0.45rem 0;

      &:not(:last-child) {
        border-bottom: 1px solid #f8fafc;
      }

      dt {
        color: #9ca3af;
        font-size: 0.86rem;
        font-weight: 600;
        flex-shrink: 0;
      }

      dd {
        margin: 0;
        font-size: 0.92rem;
        font-weight: 800;
        color: #111827;
        text-align: end;
      }
    }

    .summary-code {
      color: #6b7280;
      font-weight: 600;
    }

    .summary-desc {
      color: #6b7280;
      font-size: 0.86rem;
      line-height: 1.7;
      font-weight: 500;
      margin: 0;
    }

    /* Loading / error state card */
    .accept-state-card {
      background: #ffffff;
      border-radius: 22px;
      border: 1px solid #e5e7eb;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.04);
      padding: 2rem 1.25rem;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 1rem;
      text-align: center;

      p {
        margin: 0;
        font-size: 0.95rem;
        font-weight: 700;
        color: #111827;
        line-height: 1.6;
      }
    }

    .accept-error-card p {
      color: #b91c1c;
    }

    .btn-state-retry {
      background: #eb5757;
      color: #ffffff;
      border: none;
      border-radius: 12px;
      padding: 0.65rem 1.5rem;
      font-size: 0.9rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;
    }

    .state-back-link {
      color: #eb5757;
      font-size: 0.88rem;
      font-weight: 800;
      text-decoration: none;
    }
  `],
})
export class AcceptDealComponent implements OnInit, AfterViewInit, OnDestroy {
  private readonly dealsApi = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  @ViewChild(AddressFormComponent) addressForm?: AddressFormComponent;
  @ViewChild('acceptMapEl') acceptMapEl?: ElementRef<HTMLDivElement>;

  // Unique map element id, so this map can never collide with the form's
  // map on the same page (two Leaflet instances, two ids).
  readonly acceptMapId = 'accept-map-' + Math.random().toString(36).slice(2, 9);

  protected dealId = 0;
  protected readonly deal = signal<DealDetail | null>(null);
  protected readonly addresses = signal<UserAddress[]>([]);
  protected readonly addressesLoaded = signal(false);
  protected readonly selectedAddressId = signal<number | null>(null);
  protected readonly showAddressList = signal(false);
  protected readonly showAddAddress = signal(false);
  protected readonly selectedMethod = signal<'apple_pay' | 'mada' | 'wallet' | null>(null);
  protected readonly isProcessing = signal(false);
  protected readonly actionError = signal<string | null>(null);
  /** Wallet was picked and the balance is being checked right now. */
  protected readonly walletChecking = signal(false);
  /** Deal still loading from the API (summary, map and button wait for it). */
  protected readonly isLoadingDeal = signal(false);
  /** Set when the deal cannot be loaded — the page shows an error, not the deal screens. */
  protected readonly dealLoadError = signal<string | null>(null);

  /** Location tapped on the top map (or from "my location"), to prefill the form with. */
  protected readonly pendingLocation = signal<{ latitude: number; longitude: number } | null>(null);
  protected readonly isLocating = signal(false);
  protected readonly acceptMapStatus = signal<string | null>(null);

  private acceptMap: L.Map | null = null;
  private acceptMarker: L.Marker | null = null;
  private acceptMapTimer: ReturnType<typeof setTimeout> | null = null;
  private destroyed = false;

  // Same 6-decimal rounding as the address form (database decimal(9,6)).
  private static readonly coordScale = 1e6;
  // Default map center (Jeddah) when the selected address has no pin yet.
  private static readonly defaultCenter: L.LatLngExpression = [21.4858, 39.1925];

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }

    this.dealId = Number(this.route.snapshot.paramMap.get('id'));
    this.loadDeal();
    this.loadAddresses();
  }

  ngAfterViewInit(): void {
    this.openAcceptMap();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.destroyAcceptMap();
  }

  protected goBack(): void {
    if (globalThis.history && globalThis.history.length > 1) {
      globalThis.history.back();
    } else {
      void this.router.navigate(['/home']);
    }
  }

  protected toggleAddressSelector(): void {
    if (!this.addressesLoaded() || this.isProcessing() || this.walletChecking() || this.addressFrozen()) return;
    // Design flow: map + address + «تغيير». With no saved address, Change
    // opens the address form directly; otherwise it opens the picker.
    if (this.addresses().length === 0) {
      this.openAddAddress();
      return;
    }
    this.showAddressList.update((v) => !v);
  }

  /**
   * Once a deal is awaiting funding its delivery address is already frozen
   * from acceptance, so this screen is the payment step only.
   */
  protected addressFrozen(): boolean {
    return this.deal()?.status === 'awaiting_funding';
  }

  /** A shipping deal cannot be paid for until the buyer picks an address. */
  protected addressRequiredMissing(): boolean {
    // An awaiting-funding deal already carries its frozen address in the
    // backend, so payment there never waits for a new selection.
    return !!this.deal()?.needShipping && !this.addressFrozen() && this.selectedAddressId() === null;
  }

  protected selectAddress(addr: UserAddress): void {
    this.selectedAddressId.set(addr.id);
    this.showAddressList.set(false);
    this.syncAcceptMap();
  }

  /** Open the inline add-address form (same form and map pin as /addresses). */
  protected openAddAddress(): void {
    if (this.addresses().length >= 10) return;
    this.showAddressList.set(false);
    this.showAddAddress.set(true);
  }

  /**
   * The new address is saved by the form (POST /me/addresses), so it is
   * already one of the saved addresses — add it to the list and select it
   * for this deal.
   */
  protected onAddressSaved(saved: UserAddress): void {
    this.addresses.update((list) => [...list, saved]);
    this.selectedAddressId.set(saved.id);
    this.showAddAddress.set(false);
    this.pendingLocation.set(null);
    this.syncAcceptMap();
  }

  protected onAddressCancelled(): void {
    this.showAddAddress.set(false);
    this.pendingLocation.set(null);
    // A tap moved the preview pin — put it back on the selected address.
    this.syncAcceptMap();
  }

  /** The form's "remove pin" button: clear the top map's pin too. */
  protected onPinCleared(): void {
    if (this.acceptMarker && this.acceptMap) {
      this.acceptMap.removeLayer(this.acceptMarker);
      this.acceptMarker = null;
    }
  }

  /**
   * Tap on the top map: drop the preview pin there and open the add-address
   * form with that location prefilled (the form reverse-geocodes it into
   * city/district/street). Saving creates a normal saved address and selects
   * it for this deal. Tapping never changes a saved address in place.
   * If the form is already open, the tap moves its pin instead.
   */
  protected onAcceptMapClick(e: L.LeafletMouseEvent): void {
    if (this.addressFrozen()) return;
    if (this.addresses().length >= 10) {
      this.acceptMapStatus.set('addresses_limit');
      return;
    }
    this.acceptMapStatus.set(null);
    const lat = Math.round(e.latlng.lat * AcceptDealComponent.coordScale) / AcceptDealComponent.coordScale;
    const lng = Math.round(e.latlng.lng * AcceptDealComponent.coordScale) / AcceptDealComponent.coordScale;
    this.placeAcceptPin(lat, lng);
    this.openFormAt(lat, lng);
  }

  /** "My current location" on the top map: same flow as tapping the map. */
  protected locateOnAcceptMap(): void {
    if (this.addressFrozen()) return;
    if (this.addresses().length >= 10) {
      this.acceptMapStatus.set('addresses_limit');
      return;
    }
    if (!('geolocation' in navigator)) {
      this.acceptMapStatus.set('addresses_location_failed');
      return;
    }
    this.isLocating.set(true);
    this.acceptMapStatus.set('addresses_locating');
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        if (this.destroyed) return;
        this.isLocating.set(false);
        this.acceptMapStatus.set(null);
        const lat = Math.round(pos.coords.latitude * AcceptDealComponent.coordScale) / AcceptDealComponent.coordScale;
        const lng = Math.round(pos.coords.longitude * AcceptDealComponent.coordScale) / AcceptDealComponent.coordScale;
        this.placeAcceptPin(lat, lng, true);
        this.openFormAt(lat, lng);
      },
      () => {
        if (this.destroyed) return;
        this.isLocating.set(false);
        this.acceptMapStatus.set('addresses_location_failed');
      },
      { enableHighAccuracy: true, timeout: 10000 },
    );
  }

  /**
   * Open the add-address form at a location — or move the pin of the form
   * that is already open. Either way the location ends up as a saved address
   * selected for this deal.
   */
  private openFormAt(lat: number, lng: number): void {
    const form = this.addressForm;
    if (this.showAddAddress() && form) {
      form.setLocation(lat, lng);
    } else {
      this.pendingLocation.set({ latitude: lat, longitude: lng });
      this.showAddAddress.set(true);
    }
    this.scrollToAddForm();
  }

  /** Bring the (just opened) form into view — it sits below the map card. */
  private scrollToAddForm(): void {
    globalThis.setTimeout(() => {
      if (this.destroyed) return;
      globalThis.document.querySelector('.add-address-card')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }, 50);
  }

  private selectedAddress(): UserAddress | undefined {
    const id = this.selectedAddressId();
    return this.addresses().find((a) => a.id === id);
  }

  /** Re-centre the top map on the selected address (or clear its pin). */
  private syncAcceptMap(): void {
    const map = this.acceptMap;
    if (!map) return;
    const sel = this.selectedAddress();
    const lat = sel?.latitude ?? null;
    const lng = sel?.longitude ?? null;
    if (lat !== null && lng !== null) {
      map.setView([lat, lng], 16);
      this.placeAcceptPin(lat, lng);
    } else if (this.acceptMarker) {
      map.removeLayer(this.acceptMarker);
      this.acceptMarker = null;
    }
  }

  /**
   * The map container renders with the page, so wait a tick for Angular to
   * render it before creating the Leaflet map. The timer is tracked so it
   * can be cancelled if the page closes first.
   */
  private openAcceptMap(): void {
    if (this.acceptMapTimer !== null) globalThis.clearTimeout(this.acceptMapTimer);
    this.acceptMapTimer = globalThis.setTimeout(() => {
      this.acceptMapTimer = null;
      this.initAcceptMap();
    }, 0);
  }

  private initAcceptMap(): void {
    // The page may have been closed before the timer fired — never create a
    // map for a closed page.
    if (this.destroyed) return;
    const el = this.acceptMapEl?.nativeElement ?? globalThis.document.getElementById(this.acceptMapId);
    if (!el || this.acceptMap) return;
    const sel = this.selectedAddress();
    const lat = sel?.latitude ?? null;
    const lng = sel?.longitude ?? null;
    const hasPin = lat !== null && lng !== null;
    // scrollWheelZoom is off: the map sits at the top of a scrolling page,
    // and a wheel over it must scroll the page, not zoom the map. The +/-
    // buttons and touch pinch still zoom.
    const map = L.map(el, { scrollWheelZoom: false }).setView(
      hasPin ? [lat, lng] : AcceptDealComponent.defaultCenter,
      hasPin ? 16 : 12,
    );
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '© OpenStreetMap contributors',
    }).addTo(map);
    map.on('click', (e: L.LeafletMouseEvent) => this.onAcceptMapClick(e));
    this.acceptMap = map;
    if (hasPin) this.placeAcceptPin(lat, lng);
    map.invalidateSize();
  }

  private destroyAcceptMap(): void {
    if (this.acceptMapTimer !== null) {
      globalThis.clearTimeout(this.acceptMapTimer);
      this.acceptMapTimer = null;
    }
    if (this.acceptMap) {
      this.acceptMap.remove();
      this.acceptMap = null;
    }
    this.acceptMarker = null;
  }

  private placeAcceptPin(lat: number, lng: number, center = false): void {
    const map = this.acceptMap;
    if (!map) return;
    if (!this.acceptMarker) {
      // Same CSS-only pin as the address form (no image file to break).
      this.acceptMarker = L.marker([lat, lng], { icon: this.pinIcon() }).addTo(map);
    } else {
      this.acceptMarker.setLatLng([lat, lng]);
    }
    if (center) map.setView([lat, lng], 16);
  }

  /**
   * A CSS-only pin (no image file), so there is no marker-icon path to break
   * in the Angular build. Same pin as the address form.
   */
  private pinIcon(): L.DivIcon {
    return L.divIcon({
      className: 'etamid-pin',
      html: '<div style="width:28px;height:28px;background:#e11d48;border:3px solid #fff;border-radius:50% 50% 50% 0;transform:rotate(-45deg);box-shadow:0 2px 6px rgba(0,0,0,.35);"></div>',
      iconSize: [28, 28],
      iconAnchor: [14, 28],
    });
  }

  /** Deal creation date for the «تاريخ الطلب» row. */
  protected formatCreatedDate(): string {
    const raw = this.deal()?.createdAt;
    if (!raw) return '—';
    const d = new Date(raw);
    if (Number.isNaN(d.getTime())) return '—';
    return d.toLocaleDateString(this.lang.isAr() ? 'ar-EG-u-nu-latn' : 'en-GB', {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
    });
  }

  /** Shipping carrier name in the current language (empty when no shipment). */
  protected shippingCompanyName(): string {
    const d = this.deal();
    if (!d) return '';
    return this.lang.isAr()
      ? (d.shippingCompanyNameAr ?? '')
      : (d.shippingCompanyNameEn ?? d.shippingCompanyNameAr ?? '');
  }

  protected openWhatsApp(): void {
    const d = this.deal();
    const phone = d?.counterpartyWhatsapp?.replace(/^\+/, '').trim();
    if (!d || !phone) return;
    const text = encodeURIComponent(`مرحباً، بخصوص المعاملة رقم #${d.number} (${d.title}) على منصة اعْتَمِدْ.`);
    globalThis.open(`https://wa.me/${phone}?text=${text}`, '_blank');
  }

  protected goToReject(): void {
    void this.router.navigate(['/home'], { queryParams: { tab: 'deals', dealsTab: 'new', rejectId: this.dealId } });
  }

  protected currentAddressText(): string {
    const selected = this.addresses().find((a) => a.id === this.selectedAddressId());
    if (selected) return selected.fullText || `${selected.city}, ${selected.district || ''}`;
    // No address is selected: never show the old hardcoded sample text
    // ("3161-3203 Aram, Riyadh...") — it looked like a real saved address
    // while the list was actually empty. Say plainly that there is none.
    return this.deal()?.needShipping ? this.lang.t('addresses_none_for_deal') : this.lang.t('addresses_empty');
  }

  protected loadDeal(): void {
    // No id in the URL (or an invalid one): there is no deal to show.
    if (!this.dealId) {
      this.isLoadingDeal.set(false);
      this.dealLoadError.set('deal_detail_not_found');
      return;
    }
    this.isLoadingDeal.set(true);
    this.dealLoadError.set(null);
    this.dealsApi.getDealDetail(this.dealId).subscribe({
      next: (res: any) => {
        this.isLoadingDeal.set(false);
        if (res?.success && res.data) {
          this.deal.set(res.data);
          this.syncSelectedAddressFromDeal();
          // The map card only renders once the deal is loaded, so the map
          // has to be created after the deal arrives (ngAfterViewInit runs
          // while the loading card is still showing).
          this.openAcceptMap();
        } else {
          // Backend answered but without a deal (e.g. not found / not yours):
          // error card, never a half-empty accept screen.
          this.dealLoadError.set('deal_detail_load_error');
        }
      },
      error: () => {
        this.isLoadingDeal.set(false);
        this.dealLoadError.set('deal_detail_load_error');
      },
    });
  }

  private loadAddresses(): void {
    this.dealsApi.getMyAddresses().subscribe({
      next: (res) => {
        const list = res.data ?? [];
        this.addresses.set(list);
        this.addressesLoaded.set(true);
        const def = list.find((a) => a.isDefault) ?? list[0];
        if (def) this.selectedAddressId.set(def.id);
        this.syncSelectedAddressFromDeal();
        this.syncAcceptMap();
      },
      error: () => {
        this.addressesLoaded.set(true);
      },
    });
  }

  /**
   * An awaiting-funding deal already has its delivery address frozen from
   * acceptance; show that exact address instead of today's default.
   */
  private syncSelectedAddressFromDeal(): void {
    const frozenId = this.deal()?.shippingAddressId;
    if (frozenId && this.addresses().some((a) => a.id === frozenId)) {
      this.selectedAddressId.set(frozenId);
    }
  }

  /**
   * Picking a payment method completes the step — there is no confirm
   * button afterwards. The funding call itself accepts a pending deal and
   * carries the selected delivery address, so address + payment land in
   * one call and the deal moves straight to inspection.
   */
  protected onSelectMethod(method: 'apple_pay' | 'mada' | 'wallet'): void {
    if (this.isProcessing() || this.walletChecking()) return;
    if (!this.deal()) {
      this.actionError.set('deal_detail_load_error');
      return;
    }
    if (this.addressRequiredMissing()) {
      this.actionError.set('accept_deal_address_required');
      return;
    }
    this.selectedMethod.set(method);
    this.completeAcceptWith(method);
  }

  private completeAcceptWith(method: 'apple_pay' | 'mada' | 'wallet'): void {
    if (this.isProcessing() || this.walletChecking()) return;
    const d = this.deal();
    if (!d) {
      this.actionError.set('deal_detail_load_error');
      return;
    }
    if (this.addressRequiredMissing()) {
      this.actionError.set('accept_deal_address_required');
      return;
    }
    if (method !== 'wallet') {
      this.fundWithGateway();
      return;
    }
    // Wallet: the deduction comes from the wallet container itself — never
    // from a bank account. Read the balance first: if it covers the deal,
    // fund from the wallet at once (that call also accepts the deal); if
    // not, show the insufficient-balance message and stop — nothing is
    // accepted and the buyer picks another payment method instead.
    this.walletChecking.set(true);
    this.actionError.set(null);
    this.dealsApi.getWallet().subscribe({
      next: (res) => {
        this.walletChecking.set(false);
        const wallet = res?.success ? res.data : null;
        if (!wallet) {
          this.actionError.set('home_deal_action_error');
          return;
        }
        if (!wallet.activated || (wallet.availableBalance ?? 0) < d.amount) {
          this.actionError.set('accept_deal_wallet_insufficient');
          return;
        }
        this.fundFromWallet();
      },
      error: () => {
        this.walletChecking.set(false);
        this.actionError.set('home_deal_action_error');
      },
    });
  }

  /** The address sent with funding: only a shipping deal carries one. */
  private fundingAddressId(): number | null {
    return this.deal()?.needShipping ? this.selectedAddressId() : null;
  }

  /**
   * Wallet flow: one fund-from-wallet call accepts a pending deal and funds
   * it from the wallet balance, moving it straight to inspection. If the
   * call fails — e.g. the balance dropped after the check — the deal stays
   * unaccepted and the error shown here is the reason, never a bank prompt.
   */
  private fundFromWallet(): void {
    if (this.isProcessing()) return;
    if (!this.deal()) {
      this.actionError.set('deal_detail_load_error');
      return;
    }
    this.isProcessing.set(true);
    this.actionError.set(null);
    this.dealsApi.fundFromWallet(this.dealId, this.fundingAddressId()).subscribe({
      next: (fundRes) => {
        this.isProcessing.set(false);
        if (!fundRes.success) {
          this.actionError.set(
            fundRes.errors?.[0]?.code === 'WALLET_INSUFFICIENT_BALANCE'
              ? 'accept_deal_wallet_insufficient'
              : 'home_deal_action_error',
          );
          return;
        }
        // Accepted and funded: back to the deal detail, which shows the
        // confirmation banner for ?accepted=1.
        void this.router.navigate(['/deals', this.dealId], { queryParams: { accepted: '1' } });
      },
      error: () => {
        this.isProcessing.set(false);
        this.actionError.set('home_deal_action_error');
      },
    });
  }

  /**
   * Apple Pay / mada flow: one /fund call accepts a pending deal, freezes
   * the selected address and starts the payment session. A real provider
   * session redirects to its checkout; the current Fake provider has no
   * checkout page, so its session is completed through the existing dev
   * completion endpoint and the deal lands in inspection immediately —
   * the buyer is never left on an extra fund/confirm step.
   */
  private fundWithGateway(): void {
    if (this.isProcessing()) return;
    if (!this.deal()) {
      this.actionError.set('deal_detail_load_error');
      return;
    }
    this.isProcessing.set(true);
    this.actionError.set(null);
    this.dealsApi.fundDeal(this.dealId, this.fundingAddressId()).subscribe({
      next: (res) => {
        if (!res.success || !res.data) {
          this.isProcessing.set(false);
          this.actionError.set('home_deal_action_error');
          return;
        }
        if (res.data.provider?.toLowerCase() === 'fake') {
          this.completeFakePayment();
          return;
        }
        if (res.data.redirectUrl) {
          // Keep processing on: the browser is leaving for checkout, and a
          // second tap must not start another session meanwhile.
          globalThis.location.assign(res.data.redirectUrl);
          return;
        }
        this.isProcessing.set(false);
        this.actionError.set('home_deal_action_error');
      },
      error: () => {
        this.isProcessing.set(false);
        this.actionError.set('home_deal_action_error');
      },
    });
  }

  /** Complete the Fake provider session started by fundWithGateway(). */
  private completeFakePayment(): void {
    this.dealsApi.completeFakePayment(this.dealId).subscribe({
      next: (res) => {
        this.isProcessing.set(false);
        if (!res.success) {
          this.actionError.set('home_deal_action_error');
          return;
        }
        void this.router.navigate(['/deals', this.dealId], { queryParams: { accepted: '1' } });
      },
      error: () => {
        this.isProcessing.set(false);
        this.actionError.set('home_deal_action_error');
      },
    });
  }
}
