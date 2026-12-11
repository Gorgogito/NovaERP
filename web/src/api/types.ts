export interface TokenResponse { accessToken: string; accessTokenExpiresAt: string; refreshToken: string }
export interface Me { userId: string; tenant: string; username: string; displayName: string; permissions: string[] }
export interface UserDto { id: string; username: string; displayName: string; email: string | null; isActive: boolean; roles: string[] }
export interface RoleDto { id: string; code: string; name: string; isSystem: boolean; permissions: string[] }
export interface AuditEntry { id: number; at: string; userId: string | null; username: string | null; action: string; entity: string | null; entityId: string | null; detailJson: string | null; ip: string | null }
export interface CurrencyDto { code: string; name: string; symbol: string; decimals: number; isLocal: boolean; isActive: boolean }
export interface ExchangeRateDto { currencyCode: string; rateDate: string; buy: number; sell: number; source: string }

export const Permissions = {
  UsersRead: 'platform.users.read', UsersManage: 'platform.users.manage',
  RolesRead: 'platform.roles.read', RolesManage: 'platform.roles.manage',
  AuditRead: 'platform.audit.read', SettingsRead: 'platform.settings.read', SettingsManage: 'platform.settings.manage',
} as const
export interface NumberSeriesDto { id: string; documentType: string; code: string; nextNumber: number; padding: number; isActive: boolean }
export interface ParameterDto { key: string; validFrom: string; value: string; source: string }
export interface UdfDefinitionDto { id: string; entity: string; key: string; label: string; dataType: string; required: boolean; options: string[] | null; isSearchable: boolean; isActive: boolean; sortOrder: number }

export const AccPerms = {
  AccountsRead: 'accounting.accounts.read', AccountsManage: 'accounting.accounts.manage',
  EntriesRead: 'accounting.entries.read', EntriesPost: 'accounting.entries.post',
  PeriodsManage: 'accounting.periods.manage', ReportsRead: 'accounting.reports.read',
} as const
export interface AccountDto { code: string; name: string; nature: 'debit' | 'credit'; isPosting: boolean; isActive: boolean }
export interface DestinationRule { sourcePrefix: string; shares: { targetCode: string; percent: number }[] }
export interface PeriodDto { year: number; month: number; status: 'open' | 'closed' }
export interface JournalLineDto { lineNo: number; accountCode: string; accountName: string; debit: number; credit: number; description: string | null }
export interface JournalEntryDto { id: string; number: string; date: string; description: string; sourceType: string; reversesId: string | null; isReversed: boolean; totalDebit: number; totalCredit: number; lines: JournalLineDto[] }
export interface JournalEntrySummary { id: string; number: string; date: string; description: string; sourceType: string; total: number; isReversed: boolean }
export interface LedgerDto { accountCode: string; accountName: string; nature: string; openingBalance: number; rows: { date: string; entryNumber: string; description: string; debit: number; credit: number; balance: number }[]; closingBalance: number }
export interface TrialBalanceDto { rows: { accountCode: string; accountName: string; debit: number; credit: number; balanceDebit: number; balanceCredit: number }[]; totalDebit: number; totalCredit: number }
export interface StatementSection { title: string; lines: { accountCode: string; accountName: string; amount: number }[]; total: number }
export interface BalanceSheetDto { assets: StatementSection; liabilities: StatementSection; equity: StatementSection; periodResult: number; totalAssets: number; totalLiabilitiesAndEquity: number }
export interface IncomeStatementDto { income: StatementSection; expenses: StatementSection; netResult: number }

export const MdPerms = { PartnersRead: 'masterdata.partners.read', PartnersManage: 'masterdata.partners.manage', ItemsRead: 'masterdata.items.read', ItemsManage: 'masterdata.items.manage' } as const
export const CrmPerms = { Read: 'crm.read', Manage: 'crm.manage' } as const
export interface ContactDto { id: string; name: string; role: string | null; email: string | null; phone: string | null }
export interface PartnerSummary { id: string; code: string; docType: string; docNumber: string | null; legalName: string; isCustomer: boolean; isSupplier: boolean; isActive: boolean }
export interface PartnerDto extends PartnerSummary { tradeName: string | null; email: string | null; phone: string | null; address: string | null; paymentTermsDays: number; creditLimit: number; currencyCode: string; contacts: ContactDto[]; udf: Record<string, unknown> }
export interface UomDto { code: string; name: string; isActive: boolean }
export interface ItemDto { id: string; code: string; name: string; kind: string; uomCode: string; isSold: boolean; isPurchased: boolean; taxAffectation: string; listPrice: number; currencyCode: string; isActive: boolean; existenceType: string; udf?: Record<string, unknown> }
export interface StageDto { code: string; name: string; position: number; probability: number; isWon: boolean; isLost: boolean }
export interface OpportunitySummary { id: string; number: string; title: string; displayName: string; stageCode: string; status: string; amount: number; currencyCode: string; expectedClose: string | null }
export interface ActivityDto { id: string; kind: string; subject: string; dueAt: string | null; doneAt: string | null; notes: string | null }
export interface OpportunityDto extends OpportunitySummary { stageName: string; probability: number; contactName: string | null; contactEmail: string | null; lostReason: string | null; history: { fromStage: string | null; toStage: string; username: string | null; at: string }[]; activities: ActivityDto[] }
export interface PipelineRow { stageCode: string; stageName: string; probability: number; count: number; amount: number; weighted: number }

export const InvPerms = { Read: 'inventory.read', Manage: 'inventory.manage', Post: 'inventory.post' } as const
export interface WarehouseDto { id: string; code: string; name: string; isActive: boolean; establishment: string }
export interface StockRow { itemId: string; itemCode: string; itemName: string; warehouseId: string; warehouseCode: string; quantity: number; value: number; averageCost: number }
export interface MovementSummary { id: string; number: string; kind: string; date: string; reason: string | null; isReversed: boolean }
export interface MovementLineDto { lineNo: number; itemCode: string; itemName: string; warehouseCode: string; quantityDelta: number; valueDelta: number; unitCost: number }
export interface MovementDto extends MovementSummary { sourceType: string; reversesId: string | null; lines: MovementLineDto[] }
export interface KardexDto { itemCode: string; itemName: string; warehouseCode: string; openingQuantity: number; openingValue: number; rows: { date: string; number: string; kind: string; quantityIn: number; quantityOut: number; unitCost: number; valueDelta: number; balanceQuantity: number; balanceValue: number }[]; closingQuantity: number; closingValue: number }
export const MOVEMENT_KINDS: [string, string][] = [['receipt', 'Entrada'], ['issue', 'Salida'], ['transfer', 'Traslado'], ['adjustment_in', 'Ajuste (+)'], ['adjustment_out', 'Ajuste (−)'], ['reversal', 'Reversa']]

export const SalesPerms = { Read: 'sales.read', Manage: 'sales.manage', Confirm: 'sales.confirm', Invoice: 'sales.invoice', Void: 'sales.void', Setup: 'sales.setup' } as const
export const ApprPerms = { Read: 'approvals.read', Manage: 'approvals.manage', Decide: 'approvals.decide' } as const
export interface OrderLineDto { lineNo: number; itemId: string; itemCode: string; description: string; warehouseId: string | null; quantity: number; unitPrice: number; discountPct: number; affectation: string; netAmount: number }
export interface OrderSummary { id: string; number: string; docType: string; status: string; partnerName: string; issueDate: string; total: number; currencyCode?: string }
export interface OrderDto extends OrderSummary { partnerId: string; partnerDocType: string; issueDate: string; validUntil: string | null; notes: string | null; taxable: number; exempt: number; unaffected: number; igv: number; approvalRequestId: string | null; invoiceId: string | null; lines: OrderLineDto[]; advances?: AdvanceSummary[] | null }
export interface AdvanceSummary { id: string; docTypeCode: string; number: string; issueDate: string; affectation: string; base: number; total: number; applied: boolean; reverted: boolean }
export interface InvoiceSummary { docTypeCode: string; id: string; number: string; partnerName: string; issueDate: string; total: number; currencyCode?: string }
export interface ElectronicStatus { documentId: string; status: string; responseCode: string | null; responseDescription: string | null; environment: string | null; attempts: number; lastError: string | null; voidedAt: string | null; voidPending: boolean }
export interface InvoiceDto extends InvoiceSummary { orderNumber: string; dueDate: string; taxable: number; exempt: number; unaffected: number; igv: number; costOfSales: number; journalNumber: string | null; inventoryNumber: string | null; electronic: ElectronicStatus | null; notes: NoteSummary[] | null; reverted: boolean; operationDate: string | null; replacesNumber: string | null; replacedByNumber: string | null; detractionCode: string | null; detractionAmount: number; perceptionAmount: number; isAdvance?: boolean; advanceTotal?: number; exchangeRate?: number; lines: { lineNo: number; itemCode: string; description: string; quantity: number; netAmount: number }[] }
export interface SetupStatus { complete: boolean; items: { key: string; currentValue: string | null; suggestedValue: string; suggestedSource: string }[] }
export const ORDER_STATUS: Record<string, string> = { draft: 'Borrador', pending_approval: 'Pendiente de aprobación', confirmed: 'Confirmado', invoiced: 'Facturado', converted: 'Convertida', cancelled: 'Cancelado' }
export interface TemplateStageDto { stageNo: number; approvers: string[]; required: number }
export interface TemplateDto { id: string; documentType: string; name: string; isActive: boolean; amountMin: number | null; amountMax: number | null; discountMin: number | null; stages: TemplateStageDto[] }
export interface RequestSummary { id: string; documentType: string; documentId: string; documentNumber: string; status: string; requestedByName: string | null; createdAt: string; facts: Record<string, number> }
export interface RequestDetail { summary: RequestSummary; stages: { seq: number; templateName: string; approvers: string[]; required: number; approvals: number; status: string; decisions: { username: string; decision: string; comment: string | null }[] }[] }

export const EInvPerms = { Read: 'einvoicing.read', Send: 'einvoicing.send', Setup: 'einvoicing.setup' } as const
export interface IssuerDto { ruc: string; legalName: string; tradeName: string | null; address: string | null; detractionAccount: string | null }
export interface ElectronicDoc { id: string; sourceId: string; docTypeCode: string; number: string; status: string; responseCode: string | null; responseDescription: string | null; environment: string | null; attempts: number; lastAttemptAt: string | null; lastError: string | null; createdAt: string; delivery: 'direct' | 'summary'; voidedAt: string | null; voidPending: boolean }
export interface BatchInfo { id: string; kind: 'summary' | 'voided'; code: string; referenceDate: string; status: string; ticket: string | null; responseCode: string | null; responseDescription: string | null; environment: string | null; attempts: number; lastError: string | null; documents: number; createdAt: string }
export const BATCH_STATUS: Record<string, string> = { pending: 'Pendiente de envío', sent: 'Enviado, esperando resultado', accepted: 'Aceptado', rejected: 'Rechazado', send_error: 'Error de envío (reintentar)' }
export const DOC_NAME: Record<string, string> = { '01': 'Factura', '03': 'Boleta', '07': 'Nota de crédito', '08': 'Nota de débito', '20': 'Comprobante de retención', '40': 'Comprobante de percepción' }
/** Catálogo 22; la tasa vigente la aplica el servidor. */
export const PERCEPTION_REGIMES: Record<string, { name: string; rate: number }> = { '01': { name: 'Venta interna (2 %)', rate: 0.02 }, '02': { name: 'Combustible (1 %)', rate: 0.01 }, '03': { name: 'Tasa especial (0,5 %)', rate: 0.005 } }
export const EDOC_STATUS: Record<string, string> = { pending: 'Pendiente de envío', accepted: 'Aceptado', rejected: 'Rechazado', send_error: 'Error de envío (reintentar)' }
export interface NoteSummary { id: string; docTypeCode: string; number: string; reasonCode: string; issueDate: string; total: number; isVoided: boolean; electronicStatus: string | null; replacedByNumber: string | null }
export interface NoteDto extends NoteSummary { invoiceId: string; invoiceNumber: string; electronic: ElectronicStatus | null; warnings?: string[] | null }
export const CREDIT_REASONS: Record<string, string> = { '01': 'Anulación de la operación', '02': 'Anulación por error en el RUC', '06': 'Devolución total', '07': 'Devolución por ítem', '05': 'Descuento por ítem', '09': 'Disminución en el valor' }
export const TOTAL_REASONS = ['01', '02', '06']
export const DEBIT_REASONS: Record<string, string> = { '01': 'Intereses por mora', '02': 'Aumento en el valor', '03': 'Penalidades u otros conceptos' }

export const PurPerms = { Read: 'purchasing.read', Manage: 'purchasing.manage', Confirm: 'purchasing.confirm', Receive: 'purchasing.receive', Bill: 'purchasing.bill', Reverse: 'purchasing.reverse', Setup: 'purchasing.setup' }
export const PURCHASE_STATUS: Record<string, string> = { draft: 'Borrador', pending_approval: 'Por aprobar', confirmed: 'Confirmada', closed: 'Cerrada', cancelled: 'Cancelada' }
export interface PurchaseOrderSummary { id: string; number: string; status: string; partnerName: string; issueDate: string; total: number; currencyCode?: string }
export interface PurchaseInvoiceSummary { id: string; docTypeCode: string; number: string; partnerName: string; issueDate: string; dueDate: string; total: number; isReversed: boolean; isAdvance?: boolean; applied?: boolean; currencyCode?: string }
export interface SupplierNoteDto { id: string; number: string; reason: string; issueDate: string; total: number; isReversed: boolean }
export interface PurchaseInvoiceDto {
  id: string; orderId: string; orderNumber: string; docTypeCode: string; number: string; partnerName: string; partnerDocNumber: string | null
  issueDate: string; dueDate: string; postingDate: string; taxable: number; exempt: number; unaffected: number; igv: number; total: number; journalNumber: string
  isReversed: boolean; isAdvance?: boolean; advanceTotal?: number; currencyCode?: string; exchangeRate?: number
  lines: { lineNo: number; itemCode: string; description: string; quantity: number; netAmount: number }[]
}
export interface ExpenseDto { id: string; docTypeCode: string; number: string; partnerName: string; issueDate: string; accountCode: string; total: number; withholding: number; isReversed: boolean }
export interface AllocatableReceipt { id: string; number: string; date: string; supplierName: string; amount: number }
export const BooksPerms = { Read: 'books.read', Generate: 'books.generate' } as const
export interface BookPreview { fileName: string; rows: number; warnings: string[]; blockers: string[] }
export interface BookFile { id: string; book: string; year: number; month: number; fileName: string; rows: number; receipt: string | null; submittedAt: string | null }
export interface PurchaseOrderDto {
  id: string; number: string; status: string; currencyCode?: string; partnerId: string; partnerName: string; issueDate: string; expectedDate: string | null; notes: string | null; taxable: number; exempt: number; unaffected: number; igv: number; total: number
  lines: { lineNo: number; itemId: string; itemCode: string; description: string; warehouseId: string | null; kind: string; quantity: number; unitPrice: number; discountPct: number; netAmount: number; receivedQuantity: number; billedQuantity: number }[]
  receipts: { id: string; number: string; date: string; reference: string | null; amount: number; isReversed: boolean; journalNumber: string | null }[]
  invoices: PurchaseInvoiceSummary[]
  imports?: { id: string; number: string; date: string; landedCost: number; taxesPayable: number; isReversed: boolean; warning?: string | null }[] | null
}

export const TreasuryPerms = { Read: 'treasury.read', Collect: 'treasury.collect', Pay: 'treasury.pay', Reverse: 'treasury.reverse', Reconcile: 'treasury.reconcile', Setup: 'treasury.setup' }
export const PAYMENT_METHODS: Record<string, string> = { transfer: 'Transferencia', cash: 'Efectivo', check: 'Cheque', card: 'Tarjeta', detraction: 'Depósito de detracción', other: 'Otro' }
/** Catálogo 54 (servicios) con la tasa por defecto; el servidor calcula con la tasa vigente. */
export const DETRACTIONS: Record<string, Record<string, string>> = {
  'Bienes (más de media UIT)': { 
    '001': 'Azúcar y melaza de caña (10 %)', '003': 'Alcohol etílico (10 %)', '034': 'Minerales metálicos no auríferos (10 %)', '045': 'Minerales de oro gravados (10 %)',
  },
  'Bienes': {
    '004': 'Recursos hidrobiológicos (4 %)', '005': 'Maíz amarillo duro (4 %)', '007': 'Caña de azúcar (10 %)', '008': 'Madera (4 %)', '009': 'Arena y piedra (10 %)',
    '010': 'Residuos y desperdicios (15 %)', '011': 'Bienes gravados por renuncia a la exoneración (10 %)', '014': 'Carnes y despojos (4 %)', '016': 'Aceite de pescado (10 %)',
    '017': 'Harina de pescado (4 %)', '023': 'Leche (4 %)', '031': 'Oro gravado (10 %)', '032': 'Páprika (10 %)',
    '035': 'Bienes exonerados (1,5 %)', '036': 'Oro y minerales metálicos exonerados (1,5 %)', '039': 'Minerales no metálicos (10 %)', '041': 'Plomo (15 %)',
  },
  'Servicios': {
    '012': 'Intermediación y tercerización (12 %)', '019': 'Arrendamiento de bienes (10 %)', '020': 'Mantenimiento y reparación (12 %)', '021': 'Movimiento de carga (10 %)',
    '022': 'Otros servicios empresariales (12 %)', '024': 'Comisión mercantil (10 %)', '025': 'Fabricación por encargo (10 %)', '026': 'Transporte de personas (10 %)',
    '030': 'Construcción (4 %)', '037': 'Demás servicios gravados (12 %)', '044': 'Beneficio de minerales metálicos (12 %)',
  },
  'Transporte': { '027': 'Transporte de carga por carretera (4 %)' },
}
export const SUPPLIER_OR_SALE_DOC: Record<string, string> = { '01': 'Factura', '02': 'Recibo por honorarios', '03': 'Boleta', '12': 'Ticket', '14': 'Recibo de servicios', '00': 'Otro', '07': 'Nota de crédito', '08': 'Nota de débito', '50': 'DAM', '91': 'Factura del exterior' }
export interface OpenItemDto { id: string; sourceId: string; partnerName: string; docType: string; number: string; dueDate: string; amount: number; adjusted: number; applied: number; balance: number; daysOverdue: number; onHold: boolean; withholdingRate: number; detractionPending: number; currencyCode: string; exchangeRate: number }
export interface OpeningDto { id: string; date: string; accountId: string | null; openItemId: string | null; amount: number; journalNumber: string; isReversed: boolean }
export interface AgingRow { partnerId: string; partnerName: string; current: number; days1To30: number; days31To60: number; days61To90: number; over90: number; total: number; currencyCode: string }
export interface CashAccountDto { id: string; code: string; name: string; kind: string; ledgerCode: string; bankAccount: string | null; isActive: boolean; currencyCode: string }
export interface PaymentSummary { id: string; number: string; flow: 'in' | 'out'; date: string; partnerName: string; accountName: string; amount: number; journalNumber: string; reconciledOn: string | null; isReversed: boolean; electronicNumber: string | null; electronicStatus: string | null; currencyCode: string }
export const CURRENCIES: Record<string, string> = { PEN: 'Soles', USD: 'Dólares', EUR: 'Euros' }
export interface IgvRegimeStatus { retentionAgent: boolean; perceptionAgent: boolean; retentionRate: number }
export interface TaxRegistryStatus { counts: { kind: string; count: number }[]; matches: { kind: string; ruc: string; name: string | null; since: string | null }[] }
export const TAX_REGISTRIES: Record<string, string> = { retention_agent: 'Agentes de retención', perception_agent: 'Agentes de percepción', good_taxpayer: 'Buenos contribuyentes', perception_exempt: 'Exceptuados de percepción' }
export interface StatementView {
  lines: { id: string; date: string; description: string; reference: string | null; amount: number; paymentId: string | null; paymentNumber: string | null; dismissedReason: string | null }[]
  unmatched: { id: string; number: string; date: string; partnerName: string; reference: string | null; amount: number }[]
}
export interface AccountMovements { opening: number; closing: number; rows: PaymentSummary[] }
export interface SalesMonth { month: string; total: number; documents: number }
