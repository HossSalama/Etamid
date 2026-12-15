/** Admin user returned by GET /admin/api/auth/me and embedded in AuthResult */
export interface Admin {
  id: number;
  name: string;
  email: string;
  status: 'active' | 'disabled';
  twoFactorEnabled: boolean;
  lastLoginAt: string | null;
  roles: string[];
  permissions: string[];
}

/** Returned by /admin/api/auth/login (when 2FA not required) and /admin/api/auth/2fa/verify */
export interface AuthResult {
  accessToken: string;
  refreshToken: string;
  expiresInSeconds: number;
  admin: Admin;
}

/** Returned by POST /admin/api/auth/login */
export interface LoginResult {
  twoFactorRequired: boolean;
  twoFactorSetupRequired: boolean;
  challenge: { challengeToken: string; expiresInSeconds: number } | null;
  auth: AuthResult | null;
}

/** Role from /admin/api/roles */
export interface Role {
  id: number;
  name: string;
  description: string | null;
  permissions: string[];
}

/** Permission code from GET /admin/api/permissions */
export interface Permission {
  id: number;
  code: string;
  description: string;
}

/** Audit log entry from GET /admin/api/audit-logs */
export interface AuditLog {
  id: number;
  actorId: number | null;
  actorName: string | null;
  action: string;
  entityType: string | null;
  entityId: number | null;
  before: unknown;
  after: unknown;
  ip: string | null;
  createdAt: string;
}

/** Withdrawal request from GET /api/v1/admin/withdrawals */
export interface Withdrawal {
  id: number;
  userId: number;
  userName: string;
  amount: number;
  status: 'pending' | 'approved' | 'rejected' | 'completed';
  bankName: string | null;
  iban: string | null;
  reason: string | null;
  bankReference: string | null;
  approvedByAdminId: number | null;
  createdAt: string;
  updatedAt: string;
}

/** Full bank account for one withdrawal, from GET /api/v1/admin/withdrawals/{id}/bank-account. Revealed only on click, never in the list. */
export interface WithdrawalBankAccount {
  withdrawalId: number;
  holderName: string;
  iban: string;
  bankName: string | null;
  ibanMasked: string;
}

/** Penalty from GET /api/v1/admin/company-deals/penalties */
export interface Penalty {
  id: number;
  companyDealId: number;
  installmentId: number | null;
  amount: number;
  reason: string | null;
  waivedByAdminId: number | null;
  waivedAt: string | null;
  waivedReason: string | null;
  createdAt: string;
}

/** User counts from GET /admin/api/users/counts */
export interface UserCounts {
  sellers: number;
  buyers: number;
  companies: number;
  individuals: number;
}

/** App user item from GET /admin/api/users */
export interface AppUserListItem {
  id: number;
  code: string;
  type: 'individual' | 'company';
  name: string;
  phone: string;
  email: string;
  status: string;
  nafathVerified: boolean;
  createdAt: string;
}

/** Company profile embedded in GET /admin/api/users/{id} (null for individuals) */
export interface AppUserCompanyProfile {
  companyName: string;
  commercialRegNo: string;
  taxNo: string | null;
  ownerPhone: string;
}

/** App user detail from GET /admin/api/users/{id} */
export interface AppUserDetail extends AppUserListItem {
  language: string;
  phoneVerifiedAt: string | null;
  emailVerifiedAt: string | null;
  lastLoginAt: string | null;
  companyProfile: AppUserCompanyProfile | null;
  dealsAsBuyer: number;
  dealsAsSeller: number;
}

/** Deal item from GET /admin/api/deals */
export interface Deal {
  id: number;
  number: string;
  title: string;
  amount: number;
  currency: string;
  status: string;
  buyerId: number;
  buyerName: string;
  sellerId: number;
  sellerName: string;
  createdAt: string;
}

/** Dispute from GET /api/v1/admin/disputes */
export interface Dispute {
  id: number;
  dealId: number;
  openedByUserId: number;
  againstUserId: number;
  status: 'under_review' | 'awaiting_info' | 'resolved_buyer' | 'resolved_seller' | 'closed';
  statusText?: string;
  resolution: 'RefundBuyer' | 'ReleaseSeller' | 'Partial' | null;
  sellerPercent: number | null;
  reason: string | null;
  details: string | null;
  note: string | null;
  infoDeadline: string | null;
  resolvedByAdminId: number | null;
  createdAt: string;
  updatedAt: string;

  // ---- Detail-only fields from GET /api/v1/admin/disputes/{id} (absent on list items) ----
  number?: string;
  dealTitle?: string;
  dealAmount?: number;
  dealCurrency?: string;
  resolutionNote?: string | null;
  reasonId?: number;
  reasonNameAr?: string | null;
  reasonNameEn?: string | null;
  openedById?: number;
  openedByName?: string | null;
  againstName?: string | null;
  role?: string;
  infoDeadlineAt?: string | null;
  resolvedAt?: string | null;
  messages?: DisputeMessage[];
  attachments?: DisputeAttachment[];
  openProposal?: DisputeSettlementProposal | null;
  availableActions?: string[];
}

/** Attachment on a dispute (detail only) */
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

/** One message of a dispute thread (detail only) */
export interface DisputeMessage {
  id: number;
  senderType: string;
  senderName: string | null;
  message: string | null;
  isInternalNote: boolean;
  createdAt: string;
  attachments: DisputeAttachment[];
}

/** Open settlement proposal on a dispute (detail only) */
export interface DisputeSettlementProposal {
  id: number;
  proposedById: number;
  proposedByName: string | null;
  resolution: string;
  sellerPercent: number | null;
  status: string;
  createdAt: string;
  decidedAt: string | null;
}

/** Support ticket from GET /api/v1/admin/support/tickets */
export interface SupportTicketSummary {
  id: number;
  number: string;
  subject: string;
  status: 'open' | 'closed';
  statusText: string;
  isDispute: boolean;
  userName: string;
  assignedAdminName: string | null;
  createdAt: string;
  closedAt: string | null;
  lastMessageAt: string | null;
}

export interface TicketDetails {
  subject: string;
  message: string;
  createdByName: string;
  createdAt: string;
}

export interface DisputeFile {
  type: string;
  url: string | null;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  createdAt: string;
}

export interface DisputeDetails {
  id: number;
  number: string;
  reasonId: number;
  reason: string;
  reasonNameAr: string | null;
  reasonNameEn: string | null;
  problemDetails: string;
  files: DisputeFile[];
  openedById: number;
  openedByName: string | null;
  againstUserId: number;
  againstName: string | null;
  dealId: number;
  dealTitle: string | null;
  dealAmount: number | null;
  dealCurrency: string | null;
  status: string;
  statusText: string;
  resolution: string;
  resolutionNote: string | null;
  createdAt: string;
  resolvedAt: string | null;
}

export interface TicketReply {
  adminReply: string;
  adminName: string | null;
  fileUrl: string | null;
  createdAt: string;
}

/** Support ticket detail from GET /api/v1/admin/support/tickets/{id} */
export interface SupportTicketDetail {
  id: number;
  number: string;
  subject: string;
  status: 'open' | 'closed';
  statusText: string;
  isDispute: boolean;
  dealId: number | null;
  dealTitle: string | null;
  userName: string;
  assignedAdminName: string | null;
  createdAt: string;
  closedAt: string | null;
  ticketDetails: TicketDetails;
  disputeDetails: DisputeDetails | null;
  reply: TicketReply | null;
  messages: SupportTicketMessage[];
}

/** One message of a support ticket thread (detail only) */
export interface SupportTicketMessage {
  id: number;
  senderType: 'admin' | 'user';
  senderName: string;
  message: string;
  fileUrl: string | null;
  createdAt: string;
}
