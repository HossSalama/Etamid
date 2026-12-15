import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ApiResponse } from '../models/api-response.model';

export interface GuestContactRequest {
  name: string;
  channel: string;
  subject: string;
  message: string;
}

export interface GuestContactMessage {
  id: number;
  name: string;
  channel: string;
  subject: string;
  message: string;
  createdAt: string;
}

// One FAQ from GET /api/v1/support/faqs (localized by Accept-Language).
export interface Faq {
  id: number;
  question: string;
  answer: string;
}

// One item from GET /api/v1/lookups/ticket-subjects.
export interface TicketSubject {
  id: number;
  code: string;
  name: string;
  iconUrl?: string | null;
}

// GET /api/v1/lookups/ticket-subjects returns ONE OBJECT, not a bare list:
// the support WhatsApp number together with the subjects. (The old code
// typed data as TicketSubject[] and set the dropdown signal to the whole
// object, so @for could never iterate it and the dropdown stayed empty.)
export interface TicketSubjectsResponse {
  supportWhatsapp: string;
  subjects: TicketSubject[];
}

// The ticket created by POST /api/v1/support/contact (only what the UI shows).
export interface SupportTicket {
  id: number;
  number: string;
  subject: string;
  status: string;
}

@Injectable({
  providedIn: 'root',
})
export class SupportService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/v1/support';

  sendGuestContact(req: GuestContactRequest): Observable<ApiResponse<GuestContactMessage>> {
    return this.http.post<ApiResponse<GuestContactMessage>>(`${this.baseUrl}/contact-public`, req);
  }

  // The FAQ page: ?search= filters question + answer in both languages.
  getFaqs(search?: string): Observable<ApiResponse<Faq[]>> {
    const trimmed = (search ?? '').trim();
    const params = trimmed ? new HttpParams().set('search', trimmed) : undefined;
    return this.http.get<ApiResponse<Faq[]>>(`${this.baseUrl}/faqs`, { params });
  }

  // The subject dropdown + WhatsApp number on the registered contact page.
  // One call returns both: data is { supportWhatsapp, subjects }.
  getTicketSubjects(): Observable<ApiResponse<TicketSubjectsResponse>> {
    return this.http.get<ApiResponse<TicketSubjectsResponse>>('/api/v1/lookups/ticket-subjects');
  }

  // The WhatsApp number for the contact page (AppSettings support_whatsapp).
  getSupportWhatsapp(): Observable<ApiResponse<{ supportWhatsapp: string }>> {
    return this.http.get<ApiResponse<{ supportWhatsapp: string }>>('/api/v1/config');
  }

  // The registered contact form creates a support ticket (login required).
  sendContact(req: { subjectId: number; message: string }): Observable<ApiResponse<SupportTicket>> {
    return this.http.post<ApiResponse<SupportTicket>>(`${this.baseUrl}/contact`, req);
  }

  // ---------- Support Requests page (GET /api/v1/support/tickets + /api/v1/me/disputes) ----------

  // The user's own tickets, newest first. status: 'all' | 'open' | 'closed'
  // (the API maps 'open' to Open + InReview). Page 1, 20 items: the design
  // has no "load more", so the list shows the newest 20.
  getMyTickets(status?: string): Observable<ApiResponse<SupportTicketSummary[]>> {
    let params = new HttpParams().set('page', 1).set('pageSize', 20);
    if (status && status !== 'all') params = params.set('status', status);
    return this.http.get<ApiResponse<SupportTicketSummary[]>>(`${this.baseUrl}/tickets`, { params });
  }

  // One ticket thread: messages oldest-first, senderType 'user' | 'admin'.
  getTicketDetail(id: number): Observable<ApiResponse<SupportTicketDetail>> {
    return this.http.get<ApiResponse<SupportTicketDetail>>(`${this.baseUrl}/tickets/${id}`);
  }

  // Reply to a ticket (message ≤ 1000 chars; the API refuses closed tickets).
  postTicketMessage(id: number, message: string): Observable<ApiResponse<SupportTicketMessage>> {
    return this.http.post<ApiResponse<SupportTicketMessage>>(`${this.baseUrl}/tickets/${id}/messages`, { message });
  }

  // The user's own disputes (opened by me OR against me), newest first.
  // No status filter here: the API takes a single enum value and the "open"
  // tab spans two (UnderReview + AwaitingInfo), so the page filters
  // client-side. Page 1, 20 items, like the tickets above.
  getMyDisputes(): Observable<ApiResponse<MyDisputeSummary[]>> {
    return this.http.get<ApiResponse<MyDisputeSummary[]>>('/api/v1/me/disputes', {
      params: new HttpParams().set('page', 1).set('pageSize', 20),
    });
  }
}

// One row of GET /api/v1/support/tickets. status is 'open' | 'closed';
// statusText is the display text chosen by the API language.
export interface SupportTicketSummary {
  id: number;
  number: string;
  subject: string;
  status: string;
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

// One message of GET /api/v1/support/tickets/{id}. senderType: 'user' | 'admin'.
export interface SupportTicketMessage {
  id: number;
  senderType: string;
  senderName: string;
  message: string;
  fileUrl?: string | null;
  createdAt: string;
}

export interface SupportTicketDetail {
  id: number;
  number: string;
  subject: string;
  status: string;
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

// One row of GET /api/v1/me/disputes. status is snake_case from the API:
// 'under_review' | 'awaiting_info' | 'resolved_buyer' | 'resolved_seller' | 'closed'.
export interface MyDisputeSummary {
  id: number;
  number: string;
  dealId: number;
  dealTitle: string;
  dealAmount: number;
  status: string;
  resolution: string;
  openedByName?: string | null;
  createdAt: string;
  resolvedAt: string | null;
}
