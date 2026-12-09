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
export interface PartnerDto extends PartnerSummary { tradeName: string | null; email: string | null; phone: string | null; address: string | null; paymentTermsDays: number; creditLimit: number; currencyCode: string; contacts: ContactDto[] }
export interface UomDto { code: string; name: string; isActive: boolean }
export interface ItemDto { id: string; code: string; name: string; kind: string; uomCode: string; isSold: boolean; isPurchased: boolean; taxAffectation: string; listPrice: number; currencyCode: string; isActive: boolean }
export interface StageDto { code: string; name: string; position: number; probability: number; isWon: boolean; isLost: boolean }
export interface OpportunitySummary { id: string; number: string; title: string; displayName: string; stageCode: string; status: string; amount: number; currencyCode: string; expectedClose: string | null }
export interface ActivityDto { id: string; kind: string; subject: string; dueAt: string | null; doneAt: string | null; notes: string | null }
export interface OpportunityDto extends OpportunitySummary { stageName: string; probability: number; contactName: string | null; contactEmail: string | null; lostReason: string | null; history: { fromStage: string | null; toStage: string; username: string | null; at: string }[]; activities: ActivityDto[] }
export interface PipelineRow { stageCode: string; stageName: string; probability: number; count: number; amount: number; weighted: number }

export const InvPerms = { Read: 'inventory.read', Manage: 'inventory.manage', Post: 'inventory.post' } as const
export interface WarehouseDto { id: string; code: string; name: string; isActive: boolean }
export interface StockRow { itemId: string; itemCode: string; itemName: string; warehouseId: string; warehouseCode: string; quantity: number; value: number; averageCost: number }
export interface MovementSummary { id: string; number: string; kind: string; date: string; reason: string | null; isReversed: boolean }
export interface MovementLineDto { lineNo: number; itemCode: string; itemName: string; warehouseCode: string; quantityDelta: number; valueDelta: number; unitCost: number }
export interface MovementDto extends MovementSummary { sourceType: string; reversesId: string | null; lines: MovementLineDto[] }
export interface KardexDto { itemCode: string; itemName: string; warehouseCode: string; openingQuantity: number; openingValue: number; rows: { date: string; number: string; kind: string; quantityIn: number; quantityOut: number; unitCost: number; valueDelta: number; balanceQuantity: number; balanceValue: number }[]; closingQuantity: number; closingValue: number }
export const MOVEMENT_KINDS: [string, string][] = [['receipt', 'Entrada'], ['issue', 'Salida'], ['transfer', 'Traslado'], ['adjustment_in', 'Ajuste (+)'], ['adjustment_out', 'Ajuste (−)'], ['reversal', 'Reversa']]
