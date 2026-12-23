import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ApiResponse } from '../models/api-response.model';

export interface CreateDealRequest {
  title: string;
  buyerPhoneOrCode: string;
  description: string;
  amount: number;
  durationValue: number;
  durationUnit: 'hour' | 'day';
  needShipping: boolean;
  shippingCompanyId: number | null;
  acceptTerms: boolean;
  imagePublicId: string | null;
}

export interface CreatedDeal {
  id: number;
  number: number;
  title: string;
  description: string;
  amount: number;
  currency: string;
  status: string;
  role: string;
  counterpartyName: string;
  counterpartyCode: string;
  durationValue: number;
  durationUnit: string;
  needShipping: boolean;
  shippingCompanyId: number | null;
  shippingAddressId: number | null;
  imageUrl: string | null;
  createdAt: string;
  respondDeadlineAt: string;
}

export interface DealSummary {
  id: number;
  number: number;
  title: string;
  amount: number;
  currency: string;
  status: string;
  role: string;
  counterpartyName: string;
  counterpartyCode: string;
  createdAt: string;
  availableActions: string[];
  imageUrl: string | null;
  counterpartyId: number | null;
  needShipping: boolean;
  shippingCompanyNameAr: string | null;
  shippingCompanyNameEn: string | null;
  shippingAddressText: string | null;
}

export interface FundSession {
  paymentId: string;
  dealId: number;
  status: string;
  amount: number;
  currency: string;
  provider: string;
  providerPaymentId: string;
  redirectUrl: string;
}

/** Funding a deal from the buyer's own wallet balance (POST /deals/{id}/fund-from-wallet). */
export interface WalletFund {
  dealId: number;
  status: string;
  amount: number;
}

export interface LookupItem {
  id: number;
  code: string;
  name: string;
  iconUrl: string | null;
}

export interface DealEdit {
  id: number;
  dealId: number;
  proposedBy: string;
  status: string;
  prevAmount: number;
  prevDurationValue: number;
  prevDurationUnit: string;
  prevDescription: string;
  newAmount: number | null;
  newDurationValue: number | null;
  newDurationUnit: string | null;
  newDescription: string | null;
  createdAt: string;
  respondedAt: string | null;
}

export interface DealTimelineItem {
  from: string | null;
  to: string;
  actorType: string;
  at: string;
  note: string | null;
}

export interface DealBadge {
  text: string;
  color: string;
  remainingSeconds: number;
}

export interface DealDetail {
  id: number;
  number: number;
  title: string;
  description: string;
  amount: number;
  currency: string;
  status: string;
  role: string;
  counterpartyName: string;
  counterpartyCode: string;
  counterpartyWhatsapp: string;
  durationValue: number;
  durationUnit: string;
  needShipping: boolean;
  shippingCompanyId: number | null;
  shippingAddressId: number | null;
  feeAmount: number | null;
  sellerNetAmount: number | null;
  isDisputed: boolean;
  hasDispute?: boolean;
  createdAt: string;
  respondDeadlineAt: string;
  acceptedAt: string | null;
  fundedAt: string | null;
  deliveredAt: string | null;
  inspectionEndsAt: string | null;
  completedAt: string | null;
  expiresAt: string | null;
  contractHash: string | null;
  pendingEdit: DealEdit | null;
  availableActions: string[];
  timeline: DealTimelineItem[];
  imageUrl: string | null;
  shippingCompanyNameAr: string | null;
  shippingCompanyNameEn: string | null;
  shippingAddressText: string | null;
  badge: DealBadge | null;
}

export interface Counterparty {
  name: string;
  code: string;
  storeName: string | null;
  avatarUrl: string | null;
  emailVerified: boolean;
  nafathVerified: boolean;
  rating: number;
  successfulDeals: number;
  sellerId: number;
}

export interface BankAccount {
  holderName: string;
  ibanMasked: string;
  bankName: string;
  bankLogoUrl: string | null;
}

export interface Wallet {
  activated: boolean;
  activatedAt: string | null;
  availableBalance: number | null;
  escrowHeld: number | null;
  hasBankAccount: boolean;
  bankAccountMasked: string | null;
}

export interface WalletTransaction {
  id: number;
  type: string;
  direction: string;
  amount: number;
  balanceAfter: number | null;
  dealId: number | null;
  description: string | null;
  createdAt: string;
}

export interface Withdrawal {
  id: number;
  amount: number;
  feeAmount: number;
  ibanSnapshotMasked: string;
  status: string;
  rejectionReason: string | null;
  bankReference: string | null;
  approvedAt: string | null;
  processedAt: string | null;
  createdAt: string;
}

export interface ProposeEditRequest {
  amount?: number | null;
  durationValue?: number | null;
  durationUnit?: 'hour' | 'day' | null;
  description?: string | null;
}

export interface SellerStore {
  sellerId: number;
  sellerName: string;
  avatarUrl: string | null;
  nafathVerified: boolean;
  sellerWhatsapp: string;
  storeName: string | null;
  categoryId: number | null;
  category: string | null;
  bannerUrl: string | null;
  ratingAvg: number;
  ratingCount: number;
  successfulDeals: number;
}

export interface MyStore {
  id: number;
  name: string;
  categoryId: number | null;
  category: string | null;
  bannerUrl: string | null;
  rating: number;
  successfulDeals: number;
  bannerFileId: string | null;
}

export interface SaveStoreRequest {
  storeName: string;
  categoryId: number | null;
  bannerFileId: string | null;
}

export interface SellerReview {
  id: number;
  dealId: number;
  dealTitle: string;
  stars: number;
  comment: string | null;
  raterName: string;
  raterAvatarUrl: string | null;
  raterVerified: boolean;
  createdAt: string;
}

/// One call for a seller's whole store page (GET /sellers/{id}/reviews):
/// the store itself plus its visible reviews, paged.
export interface StorePage {
  store: SellerStore;
  reviews: {
    items: SellerReview[];
    page: number;
    pageSize: number;
    total: number;
  };
}

export interface Product {
  id: number;
  name: string;
  description: string | null;
  price: number;
  quantity: number;
  imageUrl: string | null;
  createdAt: string;
  imageFileId: string | null;
}

export interface ProductInput {
  name: string;
  description: string | null;
  price: number;
  quantity: number;
  imagePublicId: string | null;
}

export interface ImportRowError {
  row: number;
  field: string;
  code: string;
}

export interface ImportResult {
  imported: number;
  errors: ImportRowError[];
}

export interface UserAddress {
  id: number;
  label: string | null;
  recipientName: string;
  recipientPhone: string;
  city: string;
  district: string | null;
  street: string | null;
  buildingNo: string | null;
  postalCode: string | null;
  additionalNo: string | null;
  fullText: string;
  latitude: number | null;
  longitude: number | null;
  isDefault: boolean;
}

export interface AddressInput {
  label: string | null;
  recipientName: string;
  recipientPhone: string;
  city: string;
  district: string | null;
  street: string | null;
  buildingNo: string | null;
  postalCode: string | null;
  additionalNo: string | null;
  latitude: number | null;
  longitude: number | null;
}

export interface CompanyInstallmentInput {
  label: string | null;
  amount: number;
  dueDate: string;
}

export interface CreateCompanyDealRequest {
  counterpartyPhoneOrCode: string;
  counterpartyName: string | null;
  title: string;
  details: string;
  totalAmount: number;
  startDate: string;
  contractFilePublicId: string | null;
  approvalSendDaysBefore: number | null;
  approvalResponseDays: number | null;
  approvalNotes: string | null;
  penaltyPercent: number | null;
  penaltyGraceDays: number | null;
  penaltyClauses: string | null;
  wizardStep: number;
  installments: CompanyInstallmentInput[];
}

export type CompanyDealRole = 'seller' | 'buyer';
export type CompanyInstallmentStatus = 'upcoming' | 'awaiting_approval' | 'paid';

export interface CompanyInstallment {
  id: number;
  order: number;
  label: string | null;
  amount: number;
  dueDate: string;
  status: CompanyInstallmentStatus;
  approvalRequestedAt: string | null;
  approvalDeadlineAt: string | null;
  approvedAt: string | null;
  paidAt: string | null;
  isFunded: boolean;
  penaltyAmount: number | null;
  penaltyStatus: string | null;
  rejectionReason: string | null;
  availableActions: string[];
}

export interface CompanyPenalty {
  id: number;
  installmentId: number;
  penaltyPercent: number;
  baseAmount: number;
  penaltyAmount: number;
  daysLate: number;
  status: string;
  waiverReason: string | null;
  appliedAt: string;
}

export interface CompanyDealSummary {
  id: number;
  number: number;
  title: string;
  counterpartyName: string;
  counterpartyCode: string;
  counterpartyPhone: string | null;
  totalAmount: number;
  currency: string;
  status: string;
  role: CompanyDealRole;
  startDate: string;
  createdAt: string;
  availableActions: string[];
  completedAt: string | null;
  supportWhatsapp: string | null;
}

export interface CompanyDealDetail extends CompanyDealSummary {
  details: string;
  creatorName: string;
  hasContract: boolean;
  contractFileUrl: string | null;
  approvalSendDaysBefore: number | null;
  approvalResponseDays: number | null;
  approvalNotes: string | null;
  penaltyPercent: number | null;
  penaltyGraceDays: number;
  penaltyClauses: string | null;
  wizardStep: number;
  rejectReasonId: number | null;
  rejectNote: string | null;
  submittedAt: string | null;
  acceptedAt: string | null;
  installments: CompanyInstallment[];
  penalties: CompanyPenalty[];
}

export interface CompanyUpcomingInstallment {
  installmentId: number;
  dealId: number;
  dealNumber: number;
  dealTitle: string;
  counterpartyName: string;
  label: string | null;
  amount: number;
  dealTotal: number;
  dueDate: string;
  bucket: string;
}

export interface CompanyDealsHome {
  totalEntitlements: number;
  activeDealsCount: number;
  upcomingInstallments: CompanyUpcomingInstallment[];
  // List tab counts. "new" is buyer-only: pending deals waiting for my
  // acceptance as buyer. A seller's sent pending deals are listed with
  // status=pending&role=seller instead.
  tabNewCount: number;
  tabActiveCount: number;
  tabCompletedCount: number;
  // Deals that need MY action right now (pending deals where I am the
  // buyer, installments awaiting my approval, rejected installments I
  // can send for approval again as seller).
  needsAttentionCount: number;
}

export interface InstallmentFundSession {
  paymentId: string;
  companyDealId: number;
  installmentId: number;
  dealStatus: string;
  status: string;
  amount: number;
  currency: string;
  provider: string;
  providerPaymentId: string;
  redirectUrl: string;
}

export interface DisputeAttachment {
  id: number;
  fileId: number;
  fileName: string;
  fileUrl: string | null;
  contentType: string;
  sizeBytes: number;
  uploadedByName: string | null;
  createdAt: string;
}

export interface DisputeMessage {
  id: number;
  senderType: string;
  senderName: string | null;
  message: string | null;
  isInternalNote: boolean;
  createdAt: string;
  attachments: DisputeAttachment[];
}

export interface DisputeDetail {
  id: number;
  number: string;
  dealId: number;
  dealTitle: string;
  dealAmount: number;
  dealCurrency: string;
  status: string;
  statusText: string;
  resolution: string;
  resolutionNote: string | null;
  details: string;
  reasonId: number;
  reasonNameAr: string | null;
  reasonNameEn: string | null;
  openedById: number;
  openedByName: string | null;
  againstUserId: number;
  againstName: string | null;
  role: string;
  infoDeadlineAt: string | null;
  resolvedAt: string | null;
  createdAt: string;
  messages: DisputeMessage[];
  attachments: DisputeAttachment[];
  availableActions: string[];
}

@Injectable({ providedIn: 'root' })
export class DealsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/v1';

  createDeal(request: CreateDealRequest): Observable<ApiResponse<CreatedDeal>> {
    return this.http.post<ApiResponse<CreatedDeal>>(`${this.baseUrl}/deals`, request);
  }

  uploadDealImage(file: File): Observable<ApiResponse<{ fileId: string; url: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('purpose', 'deal_image');
    return this.http.post<ApiResponse<{ fileId: string; url: string }>>(`${this.baseUrl}/uploads`, formData);
  }

  getMyDeals(page = 1, pageSize = 50): Observable<ApiResponse<DealSummary[]>> {
    return this.http.get<ApiResponse<DealSummary[]>>(`${this.baseUrl}/deals`, {
      params: { page, pageSize },
    });
  }

  // acceptTerms is the buyer's REAL checkbox value from the accept page.
  // Accept takes no body: no terms flag, no delivery address (shipping
  // moves to the shipping carrier APIs). Posts null like cancelDeal does.
  acceptDeal(id: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/accept`, null);
  }

  rejectDeal(id: number, reasonId: number, note?: string): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/reject`, {
      reasonId,
      ...(note ? { note } : {}),
    });
  }

  cancelDeal(id: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/cancel`, null);
  }

  proposeEdit(id: number, request: ProposeEditRequest): Observable<ApiResponse<DealEdit>> {
    return this.http.post<ApiResponse<DealEdit>>(`${this.baseUrl}/deals/${id}/edits`, request);
  }

  approveEdit(id: number, editId: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/edits/${editId}/approve`, null);
  }

  rejectEdit(id: number, editId: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/edits/${editId}/reject`, null);
  }

  cancelEdit(id: number, editId: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/edits/${editId}/cancel`, null);
  }

  openDispute(
    id: number,
    reasonId: number,
    details: string,
    filePublicIds?: string[],
  ): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/dispute`, {
      reasonId,
      details,
      ...(filePublicIds?.length ? { filePublicIds } : {}),
    });
  }

  // ---------- Disputes ----------

  getDispute(dealId: number): Observable<ApiResponse<DisputeDetail>> {
    return this.http.get<ApiResponse<DisputeDetail>>(`${this.baseUrl}/deals/${dealId}/dispute`);
  }

  /** The parties agreed between themselves: the buyer closes the dispute and
   *  the deal continues as it was (13 Dec 2026). */
  closeDispute(dealId: number): Observable<ApiResponse<DisputeDetail>> {
    return this.http.post<ApiResponse<DisputeDetail>>(`${this.baseUrl}/deals/${dealId}/dispute/close`, null);
  }

  uploadDisputeFile(file: File): Observable<ApiResponse<{ fileId: string; url: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('purpose', 'dispute');
    return this.http.post<ApiResponse<{ fileId: string; url: string }>>(`${this.baseUrl}/uploads`, formData);
  }


  addDisputeAttachment(dealId: number, filePublicId: string): Observable<ApiResponse<DisputeAttachment>> {
    return this.http.post<ApiResponse<DisputeAttachment>>(
      `${this.baseUrl}/deals/${dealId}/dispute/attachments`,
      { filePublicId },
    );
  }

  rateDeal(id: number, stars: number, comment?: string): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/rating`, {
      stars,
      ...(comment ? { comment } : {}),
    });
  }

  getDealDetail(id: number): Observable<ApiResponse<DealDetail>> {
    return this.http.get<ApiResponse<DealDetail>>(`${this.baseUrl}/deals/${id}`);
  }

  // The lookup endpoint returns a LIST (up to 20 partial phone/code matches
  // from 2 characters); selecting a result fills the form with its code,
  // which deal creation then resolves exactly.
  lookupBuyer(q: string, companyOnly = false): Observable<ApiResponse<Counterparty[]>> {
    return this.http.get<ApiResponse<Counterparty[]>>(`${this.baseUrl}/users/lookup`, {
      params: { q, ...(companyOnly ? { companyOnly: 'true' } : {}) },
    });
  }

  // Company deals look the counterparty up by phone or code through the same
  // endpoint — with companyOnly the lookup refuses individuals, so the wizard
  // fails fast instead of at create.
  lookupSeller(q: string, companyOnly = false): Observable<ApiResponse<Counterparty[]>> {
    return this.lookupBuyer(q, companyOnly);
  }

  getLookups(type: string): Observable<ApiResponse<LookupItem[]>> {
    return this.http.get<ApiResponse<LookupItem[]>>(`${this.baseUrl}/lookups/${type}`);
  }

  /**
   * Start gateway funding. For a pending deal this is also the acceptance
   * call: the selected delivery address travels with the payment, so the
   * buyer does not make a separate accept call first.
   */
  fundDeal(id: number, shippingAddressId?: number | null): Observable<ApiResponse<FundSession>> {
    return this.http.post<ApiResponse<FundSession>>(
      `${this.baseUrl}/deals/${id}/fund`,
      shippingAddressId ? { shippingAddressId } : null,
      { headers: { 'X-Idempotency-Key': this.createIdempotencyKey() } },
    );
  }

  /**
   * Fund a deal from the buyer's own wallet balance (the container, not a
   * bank account). For a pending deal this is also the acceptance call, and
   * the selected delivery address travels with the payment.
   */
  fundFromWallet(id: number, shippingAddressId?: number | null): Observable<ApiResponse<WalletFund>> {
    return this.http.post<ApiResponse<WalletFund>>(
      `${this.baseUrl}/deals/${id}/fund-from-wallet`,
      shippingAddressId ? { shippingAddressId } : null,
      { headers: { 'X-Idempotency-Key': this.createIdempotencyKey() } },
    );
  }

  completeFakePayment(id: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/payments/dev/deals/${id}/complete`, null);
  }

  deliverDeal(id: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/deliver`, null);
  }

  releaseEscrow(id: number): Observable<ApiResponse<unknown>> {
    return this.http.post<ApiResponse<unknown>>(`${this.baseUrl}/deals/${id}/release`, null, {
      headers: { 'X-Idempotency-Key': this.createIdempotencyKey() },
    });
  }

  getShippingCompanies(): Observable<ApiResponse<LookupItem[]>> {
    return this.http.get<ApiResponse<LookupItem[]>>(`${this.baseUrl}/lookups/shipping-companies`);
  }

  getSellerStore(sellerId: number): Observable<ApiResponse<SellerStore>> {
    return this.http.get<ApiResponse<SellerStore>>(`${this.baseUrl}/sellers/${sellerId}/store`);
  }

  getSellerReviews(sellerId: number, page = 1, pageSize = 20): Observable<ApiResponse<StorePage>> {
    return this.http.get<ApiResponse<StorePage>>(`${this.baseUrl}/sellers/${sellerId}/reviews`, {
      params: { page, pageSize },
    });
  }

  getMyBankAccount(): Observable<ApiResponse<BankAccount | null>> {
    return this.http.get<ApiResponse<BankAccount | null>>(`${this.baseUrl}/me/bank-account`);
  }

  saveBankAccount(holderName: string, iban: string, bankId?: number | null): Observable<ApiResponse<BankAccount | null>> {
    return this.http.put<ApiResponse<BankAccount | null>>(`${this.baseUrl}/me/bank-account`, {
      holderName,
      iban,
      bankId: bankId ?? null,
    });
  }

  getWallet(): Observable<ApiResponse<Wallet>> {
    return this.http.get<ApiResponse<Wallet>>(`${this.baseUrl}/me/wallet`);
  }

  activateWallet(): Observable<ApiResponse<Wallet>> {
    return this.http.post<ApiResponse<Wallet>>(`${this.baseUrl}/me/wallet/activate`, {});
  }

  getWalletTransactions(page = 1, pageSize = 20): Observable<ApiResponse<WalletTransaction[]>> {
    return this.http.get<ApiResponse<WalletTransaction[]>>(`${this.baseUrl}/me/wallet/transactions`, {
      params: { page, pageSize },
    });
  }

  getMyWithdrawals(page = 1, pageSize = 20): Observable<ApiResponse<Withdrawal[]>> {
    return this.http.get<ApiResponse<Withdrawal[]>>(`${this.baseUrl}/me/wallet/withdrawals`, {
      params: { page, pageSize },
    });
  }

  requestWithdrawal(amount: number, idempotencyKey: string): Observable<ApiResponse<Withdrawal>> {
    return this.http.post<ApiResponse<Withdrawal>>(`${this.baseUrl}/me/wallet/withdrawals`, {
      amount,
      idempotencyKey,
    });
  }

  getMyStore(): Observable<ApiResponse<MyStore | null>> {
    return this.http.get<ApiResponse<MyStore | null>>(`${this.baseUrl}/me/store`);
  }

  saveMyStore(request: SaveStoreRequest): Observable<ApiResponse<MyStore | null>> {
    return this.http.put<ApiResponse<MyStore | null>>(`${this.baseUrl}/me/store`, request);
  }

  uploadBanner(file: File): Observable<ApiResponse<{ fileId: string; url: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('purpose', 'store_banner');
    return this.http.post<ApiResponse<{ fileId: string; url: string }>>(`${this.baseUrl}/uploads`, formData);
  }

  getSellerProducts(sellerId: number, page = 1, pageSize = 20): Observable<ApiResponse<Product[]>> {
    return this.http.get<ApiResponse<Product[]>>(`${this.baseUrl}/sellers/${sellerId}/products`, {
      params: { page, pageSize },
    });
  }

  getMyProducts(page = 1, pageSize = 20): Observable<ApiResponse<Product[]>> {
    return this.http.get<ApiResponse<Product[]>>(`${this.baseUrl}/me/products`, {
      params: { page, pageSize },
    });
  }

  addProduct(input: ProductInput): Observable<ApiResponse<Product>> {
    return this.http.post<ApiResponse<Product>>(`${this.baseUrl}/me/products`, input);
  }

  updateProduct(id: number, input: ProductInput): Observable<ApiResponse<Product>> {
    return this.http.put<ApiResponse<Product>>(`${this.baseUrl}/me/products/${id}`, input);
  }

  deleteProduct(id: number): Observable<ApiResponse<unknown>> {
    return this.http.delete<ApiResponse<unknown>>(`${this.baseUrl}/me/products/${id}`);
  }

  uploadProductImage(file: File): Observable<ApiResponse<{ fileId: string; url: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('purpose', 'product_image');
    return this.http.post<ApiResponse<{ fileId: string; url: string }>>(`${this.baseUrl}/uploads`, formData);
  }

  importProducts(file: File): Observable<ApiResponse<ImportResult>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.http.post<ApiResponse<ImportResult>>(`${this.baseUrl}/me/products/import`, formData);
  }

  downloadTemplate(): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/me/products/template`, { responseType: 'blob' });
  }

  getMyAddresses(): Observable<ApiResponse<UserAddress[]>> {
    return this.http.get<ApiResponse<UserAddress[]>>(`${this.baseUrl}/me/addresses`);
  }

  addAddress(input: AddressInput): Observable<ApiResponse<UserAddress>> {
    return this.http.post<ApiResponse<UserAddress>>(`${this.baseUrl}/me/addresses`, input);
  }

  updateAddress(id: number, input: AddressInput): Observable<ApiResponse<UserAddress>> {
    return this.http.put<ApiResponse<UserAddress>>(`${this.baseUrl}/me/addresses/${id}`, input);
  }

  deleteAddress(id: number): Observable<ApiResponse<unknown>> {
    return this.http.delete<ApiResponse<unknown>>(`${this.baseUrl}/me/addresses/${id}`);
  }

  setDefaultAddress(id: number): Observable<ApiResponse<unknown>> {
    return this.http.put<ApiResponse<unknown>>(`${this.baseUrl}/me/addresses/${id}/default`, {});
  }

  // ---------- Company deals ----------
  getCompanyDeals(
    status?: string,
    page = 1,
    pageSize = 20,
    tab?: string,
    role?: CompanyDealRole,
  ): Observable<ApiResponse<CompanyDealSummary[]>> {
    return this.http.get<ApiResponse<CompanyDealSummary[]>>(`${this.baseUrl}/company-deals`, {
      params: {
        ...(status ? { status } : {}),
        ...(tab ? { tab } : {}),
        ...(role ? { role } : {}),
        page,
        pageSize,
      },
    });
  }

  getCompanyDealsHome(): Observable<ApiResponse<CompanyDealsHome>> {
    return this.http.get<ApiResponse<CompanyDealsHome>>(`${this.baseUrl}/company-deals/home`);
  }

  getCompanyUpcomingInstallments(
    page = 1,
    pageSize = 20,
  ): Observable<ApiResponse<CompanyUpcomingInstallment[]>> {
    return this.http.get<ApiResponse<CompanyUpcomingInstallment[]>>(
      `${this.baseUrl}/company-deals/upcoming-installments`,
      { params: { page, pageSize } },
    );
  }

  downloadCompanyEContract(id: number): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/company-deals/${id}/e-contract`, { responseType: 'blob' });
  }

  getCompanyDeal(id: number): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.get<ApiResponse<CompanyDealDetail>>(`${this.baseUrl}/company-deals/${id}`);
  }

  createCompanyDeal(request: CreateCompanyDealRequest): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(`${this.baseUrl}/company-deals`, request);
  }

  acceptCompanyDeal(id: number): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(`${this.baseUrl}/company-deals/${id}/accept`, { acceptTerms: true });
  }

  rejectCompanyDeal(id: number, reasonId: number, note?: string): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(`${this.baseUrl}/company-deals/${id}/reject`, {
      reasonId,
      ...(note ? { note } : {}),
    });
  }

  cancelCompanyDeal(id: number): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(`${this.baseUrl}/company-deals/${id}/cancel`, {});
  }

  requestInstallmentApproval(dealId: number, installmentId: number): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(
      `${this.baseUrl}/company-deals/${dealId}/installments/${installmentId}/request-approval`, {});
  }

  approveInstallment(dealId: number, installmentId: number): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(
      `${this.baseUrl}/company-deals/${dealId}/installments/${installmentId}/approve`, {});
  }

  rejectInstallment(
    dealId: number,
    installmentId: number,
    reasonId: number,
    note?: string,
  ): Observable<ApiResponse<CompanyDealDetail>> {
    return this.http.post<ApiResponse<CompanyDealDetail>>(
      `${this.baseUrl}/company-deals/${dealId}/installments/${installmentId}/reject`,
      { reasonId, ...(note ? { note } : {}) });
  }

  fundInstallment(dealId: number, installmentId: number): Observable<ApiResponse<InstallmentFundSession>> {
    return this.http.post<ApiResponse<InstallmentFundSession>>(
      `${this.baseUrl}/company-deals/${dealId}/installments/${installmentId}/fund`, null, {
        headers: { 'X-Idempotency-Key': this.createIdempotencyKey() },
      });
  }

  uploadContractFile(file: File): Observable<ApiResponse<{ fileId: string; url: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('purpose', 'contract');
    return this.http.post<ApiResponse<{ fileId: string; url: string }>>(`${this.baseUrl}/uploads`, formData);
  }

  private createIdempotencyKey(): string {
    return globalThis.crypto?.randomUUID?.()
      ?? `${Date.now()}-${Math.random().toString(16).slice(2)}-${Math.random().toString(16).slice(2)}`;
  }
}
