import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { AdminApiService } from '../../core/services/admin-api.service';
import { AdminAuthService } from '../../core/services/admin-auth.service';
import { AdminLanguageService } from '../../core/services/admin-language.service';
import { ApiMeta } from '../../core/models/api-response.model';
import { Withdrawal, WithdrawalBankAccount } from '../../core/models/admin.models';

@Component({
  selector: 'app-withdrawals',
  imports: [FormsModule],
  templateUrl: './withdrawals.component.html',
  styleUrl: './withdrawals.component.scss',
})
export class WithdrawalsComponent implements OnInit {
  protected readonly api  = inject(AdminApiService);
  protected readonly auth = inject(AdminAuthService);
  protected readonly lang = inject(AdminLanguageService);

  protected items        = signal<Withdrawal[]>([]);
  protected meta         = signal<ApiMeta | null>(null);
  protected loading      = signal(true);
  protected error        = signal('');
  protected statusFilter = signal('');
  protected page         = signal(1);

  protected activeModal  = signal<'approve' | 'reject' | null>(null);
  protected selectedItem = signal<Withdrawal | null>(null);
  protected modalInput   = signal('');
  protected modalLoading = signal(false);
  protected modalError   = signal('');

  // Full bank account for one withdrawal: fetched only when the operator
  // asks for it, never as part of the list. One expanded row at a time.
  protected bankDetailsFor = signal<number | null>(null);
  protected bankDetails    = signal<WithdrawalBankAccount | null>(null);
  protected bankLoading    = signal(false);
  protected bankError      = signal('');
  protected ibanCopied     = signal(false);

  protected readonly canApprove  = this.auth.hasPermission('admin.withdrawals.approve');
  protected readonly canView     = this.auth.hasPermission('admin.withdrawals.view');

  ngOnInit(): void {
    if (this.canView) this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set('');
    this.api.listWithdrawals({ status: this.statusFilter() || undefined, page: this.page(), pageSize: 20 }).subscribe({
      next: (res) => {
        this.loading.set(false);
        if (res.success) { this.items.set(res.data ?? []); this.meta.set(res.meta ?? null); }
        else this.error.set(res.message);
      },
      error: (err: HttpErrorResponse) => {
        this.loading.set(false);
        const code = err.error?.errors?.[0]?.code;
        this.error.set(code === 'ADMIN_FORBIDDEN' ? this.lang.t('forbidden') : (err.error?.message ?? this.lang.t('error_generic')));
      },
    });
  }

  protected applyFilter(): void { this.page.set(1); this.load(); }
  protected goPage(p: number): void { this.page.set(p); this.load(); }

  protected openModal(type: 'approve' | 'reject', item: Withdrawal): void {
    this.selectedItem.set(item);
    this.activeModal.set(type);
    this.modalInput.set('');
    this.modalError.set('');
    // Approve-only flow: approval IS the payout, so the account the money
    // goes to is shown in this modal before the operator confirms.
    if (type === 'approve') this.loadBankDetails(item);
  }

  protected toggleBankDetails(item: Withdrawal): void {
    if (this.bankDetailsFor() === item.id) {
      this.bankDetailsFor.set(null);
      this.bankDetails.set(null);
      this.bankError.set('');
      this.ibanCopied.set(false);
      return;
    }
    this.loadBankDetails(item);
  }

  protected loadBankDetails(item: Withdrawal): void {
    this.bankDetailsFor.set(item.id);
    this.bankDetails.set(null);
    this.bankError.set('');
    this.ibanCopied.set(false);
    this.bankLoading.set(true);
    this.api.getWithdrawalBankAccount(item.id).subscribe({
      next: (res) => {
        this.bankLoading.set(false);
        if (res.success && res.data) this.bankDetails.set(res.data);
        else this.bankError.set(res.message ?? this.lang.t('wd_bank_error'));
      },
      error: (err: HttpErrorResponse) => {
        this.bankLoading.set(false);
        this.bankError.set(err.error?.message ?? this.lang.t('wd_bank_error'));
      },
    });
  }

  protected copyIban(): void {
    const iban = this.bankDetails()?.iban;
    const clipboard = navigator.clipboard;
    if (!iban || !clipboard) return;
    clipboard.writeText(iban).then(
      () => {
        this.ibanCopied.set(true);
        setTimeout(() => this.ibanCopied.set(false), 2000);
      },
      () => this.ibanCopied.set(false),
    );
  }

  protected closeModal(): void {
    this.activeModal.set(null);
    this.selectedItem.set(null);
    this.modalLoading.set(false);
    this.modalError.set('');
  }

  protected confirmModal(): void {
    const type = this.activeModal();
    const item = this.selectedItem();
    if (!type || !item || this.modalLoading()) return;
    if (type === 'reject' && !this.modalInput().trim()) {
      this.modalError.set(this.lang.t('error_generic')); return;
    }
    this.modalLoading.set(true);
    this.modalError.set('');
    // Approve-only flow: approving completes the withdrawal at once —
    // there is no complete step and no bank reference anymore.
    const obs = type === 'approve'
      ? this.api.approveWithdrawal(item.id)
      : this.api.rejectWithdrawal(item.id, this.modalInput().trim());
    obs.subscribe({
      next: (res) => {
        this.modalLoading.set(false);
        if (res.success) { this.closeModal(); this.load(); }
        else this.modalError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => {
        this.modalLoading.set(false);
        this.modalError.set(err.error?.message ?? this.lang.t('error_generic'));
      },
    });
  }

  protected statusBadge(status: string): string {
    switch (status) {
      case 'pending':   return 'badge badge-warning';
      case 'approved':  return 'badge badge-info';
      case 'completed': return 'badge badge-success';
      case 'rejected':  return 'badge badge-danger';
      default:          return 'badge badge-neutral';
    }
  }

  protected statusLabel(status: string): string {
    switch (status) {
      case 'pending':   return this.lang.t('wd_status_pending');
      case 'approved':  return this.lang.t('wd_status_approved');
      case 'completed': return this.lang.t('wd_status_completed');
      case 'rejected':  return this.lang.t('wd_status_rejected');
      default: return status;
    }
  }

  protected formatSAR(amount: number): string {
    return amount.toLocaleString('ar-SA', { style: 'currency', currency: 'SAR', maximumFractionDigits: 2 });
  }

  protected formatDate(dt: string): string {
    return new Date(dt).toLocaleString(this.lang.currentLang() === 'ar' ? 'ar-SA' : 'en-US', { dateStyle: 'medium', timeStyle: 'short' });
  }

  protected pages(): number[] {
    const m = this.meta();
    if (!m) return [];
    return Array.from({ length: m.totalPages }, (_, i) => i + 1);
  }
}
