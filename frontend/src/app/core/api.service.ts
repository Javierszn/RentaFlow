import { HttpClient, HttpContext, HttpErrorResponse, HttpEvent, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { EMPTY, Observable, catchError, expand, map, of, reduce, throwError } from 'rxjs';
import {
  ApprovePaymentRequest, AssistantReply, AuditView, BillingCycleView, ChangePasswordRequest, ChargeFilters, ChargePaymentView,
  ChargeReportFormat, ChargeReportView, ChargeView, ContractRequest, ContractView, DashboardView, InvoiceView,
  ExpenseFilters, ExpenseRequest, ExpenseView, ExtraordinaryChargeRequest, LeaseTenantRequest, LeaseTenantView, LeaseTermsRequest,
  OrganizationSettings, OrganizationSettingsView, ProfileView, PropertyRequest, PropertyView, RecordPaymentRequest, RenewContractRequest, UnitRequest, UnitView,
  UserRequest, UserView,
} from './api.models';
import { SILENT_ERROR } from './error.interceptor';

function filterParams(filters: ChargeFilters | ExpenseFilters): Record<string, string> {
  const params: Record<string, string> = {};
  for (const [key, value] of Object.entries(filters)) if (value) params[key] = value;
  return params;
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  properties(): Observable<PropertyView[]> { return this.all('/api/properties'); }
  units(propertyId: string): Observable<UnitView[]> { return this.all('/api/properties/' + propertyId + '/units'); }
  tenants(): Observable<LeaseTenantView[]> { return this.all('/api/lease-tenants'); }
  users(): Observable<UserView[]> { return this.all('/api/users'); }
  contracts(): Observable<ContractView[]> { return this.all('/api/contracts'); }
  charges(month?: string, filters: ChargeFilters = {}): Observable<ChargeView[]> {
    const params = filterParams(filters);
    if (month) params['month'] = month;
    return this.all('/api/charges', params);
  }

  saveProperty(value: PropertyRequest, id?: string): Observable<PropertyView> {
    return this.save('/api/properties', value, id);
  }
  saveUnit(propertyId: string, value: UnitRequest, id?: string): Observable<UnitView> {
    return this.save('/api/properties/' + propertyId + '/units', value, id);
  }
  saveTenant(value: LeaseTenantRequest, id?: string): Observable<LeaseTenantView> {
    return this.save('/api/lease-tenants', value, id);
  }
  createContract(value: ContractRequest): Observable<ContractView> {
    return this.http.post<ContractView>('/api/contracts', value);
  }
  changeContractTerms(id: string, terms: LeaseTermsRequest): Observable<ContractView> {
    return this.http.put<ContractView>('/api/contracts/' + id + '/terms', { terms });
  }
  terminateContract(id: string): Observable<ContractView> {
    return this.http.post<ContractView>('/api/contracts/' + id + '/terminate', null);
  }
  renewContract(id: string, value: RenewContractRequest): Observable<ContractView> {
    return this.http.post<ContractView>('/api/contracts/' + id + '/renew', value);
  }
  extraordinaryCharge(value: ExtraordinaryChargeRequest): Observable<ChargeView> {
    return this.http.post<ChargeView>('/api/charges/extraordinary', value);
  }
  manualLateFee(id: string, amount: number): Observable<ChargeView> {
    return this.http.post<ChargeView>('/api/charges/' + id + '/late-fee', { amount });
  }
  createUser(value: UserRequest): Observable<UserView> {
    return this.http.post<UserView>('/api/users', value);
  }
  dashboard(month: string, propertyId: string): Observable<DashboardView> {
    const params: Record<string, string> = propertyId ? { month, propertyId } : { month };
    return this.http.get<DashboardView>('/api/dashboard/summary', { params });
  }
  runCycle(): Observable<BillingCycleView> {
    return this.http.post<BillingCycleView>('/api/billing/run-cycle', null);
  }
  approve(id: string, input?: ApprovePaymentRequest): Observable<ChargeView> {
    return this.http.post<ChargeView>('/api/charges/' + id + '/approve', input ?? null);
  }
  recordPayment(id: string, input: RecordPaymentRequest): Observable<ChargeView> {
    return this.http.post<ChargeView>('/api/charges/' + id + '/payments', input);
  }
  payments(id: string): Observable<ChargePaymentView[]> {
    return this.http.get<ChargePaymentView[]>('/api/charges/' + id + '/payments');
  }
  reject(id: string, reason: string): Observable<ChargeView> {
    return this.http.post<ChargeView>('/api/charges/' + id + '/reject', { reason });
  }
  upload(id: string, file: File): Observable<HttpEvent<ChargeView>> {
    const body = new FormData();
    body.append('file', file, file.name);
    return this.http.post<ChargeView>('/api/charges/' + id + '/receipt', body,
      { observe: 'events', reportProgress: true });
  }
  issueInvoice(id: string): Observable<InvoiceView> {
    return this.http.post<InvoiceView>('/api/charges/' + id + '/invoice', null);
  }
  invoice(id: string): Observable<InvoiceView | null> {
    return this.http.get<InvoiceView>('/api/charges/' + id + '/invoice', {
      context: new HttpContext().set(SILENT_ERROR, true),
    }).pipe(catchError((error: HttpErrorResponse) =>
      error.status === 404 ? of(null) : throwError(() => error)));
  }
  whatsApp(id: string): Observable<{ url: string }> {
    return this.http.get<{ url: string }>('/api/charges/' + id + '/whatsapp');
  }
  receipt(id: string): Observable<HttpResponse<Blob>> {
    return this.blob('/api/charges/' + id + '/receipt');
  }
  paymentPdf(id: string): Observable<HttpResponse<Blob>> {
    return this.blob('/api/charges/' + id + '/payment-receipt');
  }
  invoiceXml(id: string): Observable<HttpResponse<Blob>> {
    return this.blob('/api/charges/' + id + '/invoice/xml');
  }
  monthlyCut(month: string): Observable<HttpResponse<Blob>> {
    return this.blob('/api/reports/monthly-cut', new HttpParams().set('month', month));
  }
  chargeReport(filters: ChargeFilters, page: number, size: number): Observable<ChargeReportView> {
    return this.http.get<ChargeReportView>('/api/reports/charges', { params: { ...filterParams(filters), page, size } });
  }
  exportCharges(filters: ChargeFilters, format: ChargeReportFormat): Observable<HttpResponse<Blob>> {
    return this.blob('/api/reports/charges/export', new HttpParams({ fromObject: { ...filterParams(filters), format } }));
  }
  organizationSettings(): Observable<OrganizationSettingsView> {
    return this.http.get<OrganizationSettingsView>('/api/organization/settings');
  }
  updateOrganization(value: OrganizationSettings): Observable<OrganizationSettingsView> {
    return this.http.put<OrganizationSettingsView>('/api/organization/settings', value);
  }
  expenses(filters: ExpenseFilters): Observable<ExpenseView[]> {
    return this.all('/api/expenses', filterParams(filters));
  }
  createExpense(value: ExpenseRequest): Observable<ExpenseView> {
    return this.http.post<ExpenseView>('/api/expenses', value);
  }
  deleteExpense(id: string): Observable<void> {
    return this.http.delete<void>('/api/expenses/' + id);
  }
  profile(): Observable<ProfileView> { return this.http.get<ProfileView>('/api/profile'); }
  updateProfile(fullName: string): Observable<ProfileView> {
    return this.http.put<ProfileView>('/api/profile', { fullName });
  }
  changePassword(value: ChangePasswordRequest): Observable<void> {
    return this.http.put<void>('/api/profile/password', value);
  }
  avatar(): Observable<Blob> {
    return this.http.get('/api/profile/avatar', { responseType: 'blob', context: new HttpContext().set(SILENT_ERROR, true) });
  }
  uploadAvatar(file: File): Observable<ProfileView> {
    const body = new FormData();
    body.append('file', file);
    return this.http.post<ProfileView>('/api/profile/avatar', body);
  }
  deleteAvatar(): Observable<ProfileView> { return this.http.delete<ProfileView>('/api/profile/avatar'); }
  askAssistant(question: string): Observable<AssistantReply> {
    return this.http.post<AssistantReply>('/api/assistant/ask', { question });
  }
  audit(page: number, size: number, entityId: string): Observable<AuditView[]> {
    const params = new HttpParams({ fromObject: { page, size, ...(entityId ? { entityId } : {}) } });
    return this.http.get<AuditView[]>('/api/audit', { params });
  }

  private blob(url: string, params?: HttpParams): Observable<HttpResponse<Blob>> {
    return this.http.get(url, { params, observe: 'response', responseType: 'blob' });
  }
  private save<T>(url: string, value: object, id?: string): Observable<T> {
    return id ? this.http.put<T>(url + '/' + id, value) : this.http.post<T>(url, value);
  }
  private all<T>(url: string, params: Record<string, string> = {}): Observable<T[]> {
    const size = 100;
    const load = (page: number) => this.http.get<T[]>(url, { params: { ...params, page, size } })
      .pipe(map(rows => ({ page, rows })));
    return load(1).pipe(
      expand(result => result.rows.length === size ? load(result.page + 1) : EMPTY),
      reduce((items, result) => { items.push(...result.rows); return items; }, [] as T[]),
    );
  }
}

