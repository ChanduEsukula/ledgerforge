import defaultEvaluationArtifacts from '../data/evaluationArtifacts.json'

export type AccountId = 'checking' | 'savings'
export interface Account {
  id: AccountId
  name: string
  number: string
  balance: number
  accent: 'blue' | 'violet'
}
export interface Transaction {
  id: string
  type: 'Transfer' | 'Deposit'
  createdAt: string
  source: AccountId | null
  destination: AccountId | null
  amount: number
  status: 'Completed'
}
export interface BankingSnapshot { accounts: Account[]; transactions: Transaction[] }
export interface AssistantHistoryItem {
  role: 'user' | 'assistant'
  content: string
}
export interface AssistantFindingItem {
  claim: string
  evidenceIds: string[]
}
export interface AssistantEvidenceCardItem {
  evidenceId: string
  tool: string
  kind: string
  title: string
  summary: string
  transactionRef: string | null
  accountRef: string | null
  amount: number | null
  occurredOn: string | null
  observedAt: string
}
export interface AssistantResponse {
  responseId: string
  status: 'completed' | 'needs_clarification' | 'inconclusive'
  reply: string
  findings: AssistantFindingItem[]
  assumptionsAndUncertainties: string[]
  evidenceCards: AssistantEvidenceCardItem[]
  modelTurns: number
  toolCalls: number
  isReadOnly: boolean
}
export interface SpendingPeriodCoverage {
  period: string
  periodStartUtc: string
  periodEndExclusiveUtc: string
  totalStatementEntriesInPeriod: number
  evaluatedStatementEntryCount?: number
  evaluatedSpendingTransactionCount: number
  excludedOwnAccountTransferCount: number
  excludedCreditInflowCount: number
  isCompletePeriodCoverage: boolean
}
export interface CategorySpendingBreakdown {
  category: string
  actualSpending: number
  budgetAmount: number | null
  remainingAmount: number | null
  isOverBudget: boolean
  transactionCount: number
  budgetStatus?: string
  isPartialSpending?: boolean
  isRemainingAmountProvisional?: boolean
}
export interface CategorizedSpendingTransaction {
  transactionRef: string
  accountRef: string
  accountLabel: string
  operationType: string
  amount: number
  category: string
  occurredOn: string
}
export interface MonthlySpendingSummary {
  period: string
  observedAt: string
  coverage: SpendingPeriodCoverage
  totalSpending: number
  uncategorizedSpending: number
  totalBudgeted: number
  totalRemainingAcrossBudgetedCategories: number
  excludedOwnAccountTransfers: number
  categories: CategorySpendingBreakdown[]
  spendingTransactions: CategorizedSpendingTransaction[]
  supportedCategories: string[]
  isPartialSpending?: boolean
  areRemainingBudgetsProvisional?: boolean
  incompleteCoverageWarning?: string | null
}
export interface CardSimTransactionFeatures {
  amount: number
  creditCard: number
  remote: number
  hour: number
  distance: number
}
export interface RiskFeatureContribution {
  feature: string
  value: number
  referenceValue: number
  scoreDelta: number
  direction: string
}
export interface PaymentRiskAssessment {
  assessmentId: string
  operationId: string
  ownerUserId: string
  sourceAccountId: string
  destinationAccountId: string
  amount: number
  description: string
  status: string
  modelName: string
  modelVersion: string
  featureSchemaVersion: string
  riskScore: number | null
  rawLogOdds: number | null
  riskCategory: string
  advisoryDecision: string
  elevatedThreshold: number
  reviewThreshold: number
  features: CardSimTransactionFeatures | null
  featureContributions: RiskFeatureContribution[]
  explanationSummary: string
  limitations: string[]
  evaluatedAt: string | null
}
export interface SimulatedCardTransactionResult {
  transfer: {
    transferId: string
    sourceAccountId: string
    destinationAccountId: string
    amount: number
    status: string
    description: string
    occurredOn: string
  }
  riskAssessment: PaymentRiskAssessment
}
export interface TransferEvidenceObservation {
  tool: string
  observedAt: string
  facts: Record<string, unknown>
}
export interface JournalPosting {
  postingId: string
  ledgerAccountId: string
  bankingAccountId: string | null
  accountType: string
  direction: 'Debit' | 'Credit' | string
  amountMinorUnits: number
  amount: number
  currency: string
}

export interface JournalEntryDetail {
  journalEntryId: string
  operationType: string
  operationId: string
  currency: string
  totalDebitsMinorUnits: number
  totalCreditsMinorUnits: number
  totalDebits: number
  totalCredits: number
  isBalanced: boolean
  occurredOn: string
  postings: JournalPosting[]
}

export interface TransferEvidenceBundle {
  transferId: string
  generatedAt: string
  observations: TransferEvidenceObservation[]
  deterministicSummary: string
  recommendedOperatorChecks: string[]
  invariantsEnforced: string[]
  isReadOnly: boolean
}

export interface SupervisedModelMetricArtifact {
  key: string
  name: string
  algorithm: string
  version: string
  isPrimary: boolean
  threshold: number
  sampleCount: number
  positiveCount: number
  negativeCount: number
  prAuc: number
  rocAuc: number | null
  precision: number
  recall: number
  f1Score: number
  specificity: number
  falsePositiveRate: number
  brierScore: number
  ece: number
  latencyMs: number
  confusionMatrix: { tn: number; fp: number; fn: number; tp: number }
  featureImportance: Array<{ feature: string; importance: number }>
}

export interface UnsupervisedAnomalyMetricArtifact {
  key: string
  name: string
  algorithm: string
  version: string
  threshold: number
  sampleCount: number
  anomalyCount: number
  normalCount: number
  precision: number
  recall: number
  f1Score: number
  falsePositiveRate: number
  prAuc: number | null
  rocAuc: number | null
  latencyMs: number
  confusionMatrix: { tn: number; fp: number; fn: number; tp: number }
  modelComplexity: Record<string, unknown>
}

export interface MlEvaluationArtifacts {
  metadata: {
    title: string
    createdAtUtc: string
    environment: { pythonVersion: string; platform: string; processor: string }
    dataset: {
      name: string
      generatorVersion: string
      commit: string
      seed: number
      nPayers: number
      nDays: number
      totalTransactions: number
      fraudPrevalence: number
    }
    splits: {
      trainSamples: number
      calibrationSamples: number
      validationSamples: number
      testSamples: number
      testPrevalence: number
    }
    artifactsSha256: Record<string, string>
  }
  supervisedModels: SupervisedModelMetricArtifact[]
  unsupervisedAnomalyModels: UnsupervisedAnomalyMetricArtifact[]
}

export interface LiveFraudInferenceRequest {
  transaction_id: string
  amount: number
  credit_card: number
  remote: number
  hour: number
  distance: number
  payer_prior_tx_count_24h?: number
  model_preference?: 'hist_gradient_boosting' | 'random_forest' | 'logistic_regression' | 'rule_baseline'
}

export interface LiveFeatureContribution {
  feature_name: string
  feature_value: number
  contribution: number
  direction: 'increases_risk' | 'decreases_risk' | 'neutral'
  narrative: string
}

export interface LiveFraudInferenceResponse {
  transaction_id: string
  model_name: string
  model_version: string
  fraud_probability: number
  risk_band: 'Low' | 'Medium' | 'High'
  threshold: number
  top_contributing_features: LiveFeatureContribution[]
  inference_latency_ms: number
  is_advisory_only: boolean
  authoritative_accounting_impact: string
}

export interface LiveAnomalyInferenceRequest {
  transaction_id: string
  amount: number
  credit_card: number
  remote: number
  hour: number
  distance: number
  method?: 'autoencoder' | 'isolation_forest' | 'statistical'
}

export interface LiveAnomalyInferenceResponse {
  transaction_id: string
  method: string
  model_version: string
  anomaly_score: number
  is_anomaly: boolean
  threshold: number
  reconstruction_error?: number | null
  inference_latency_ms: number
  is_advisory_only: boolean
  authoritative_accounting_impact: string
}
interface ProvisionedAccount { accountId: string; name: string; balance: number }
interface DemoSession { sessionId: string; accessToken: string; expiresAt: string; accounts: ProvisionedAccount[] }
interface AccountDetails { accountId: string; balance: number }
interface StatementEntry {
  operationId: string; accountId: string; operationType: string; direction: string
  amount: number; occurredOn: string
}
interface Statement { entries: StatementEntry[] }

const messages: Record<number, string> = {
  400: 'Check the request and try again.',
  401: 'Your demo session has expired or is no longer valid. Start Fresh to continue.',
  403: 'This action or account is not available in your demo session.',
  404: 'Demo sessions are unavailable. The local API must have Demo__Enabled=true.',
  409: 'The operation was rejected because of a conflict. Refresh account data and try again.',
  429: 'The demo limit has been reached. Sessions allow 20 financial attempts; new sessions also have provisioning limits.',
}
// Classify only known ProblemDetails fields; never display arbitrary server details.
function problemMessage(status: number, path: string, problem: unknown): string | undefined {
  if (!problem || typeof problem !== 'object') return undefined
  const { title, errors } = problem as { title?: unknown; errors?: unknown }
  if (status === 400) {
    if (title === 'Invalid amount' || title === 'Demo operations cannot exceed 100 demo units') {
      return 'Enter an amount between 0.01 and 100 demo units.'
    }
    if (errors && typeof errors === 'object') {
      const fields = Object.entries(errors)
      if (fields.some(([field]) => field.toLowerCase() === 'amount')) {
        return 'Enter an amount between 0.01 and 100 demo units.'
      }
      if (path === 'transfers' && fields.some(([field, values]) => field.toLowerCase() === 'destinationaccountid'
        && Array.isArray(values) && values.some(value => typeof value === 'string' && value.includes('must not be equal')))) {
        return 'Choose different source and destination accounts.'
      }
    }
  }
  if (status === 409 && (path === 'transfers' || path === 'risk/simulated-card-transactions')) {
    if (title === 'Insufficient funds') return 'The source account has insufficient funds for this transfer.'
    if (title === 'Invalid transfer') return 'Choose different source and destination accounts.'
    if (title === 'Idempotency conflict') return 'This request key was already used for a different operation. Start a new operation.'
    if (title === 'Inactive account') return 'One of these accounts is inactive. Refresh account data before transferring.'
  }
  if (status === 401 && title === 'Demo session expired') return 'Your demo session has expired. Start Fresh to continue.'
  if (path === 'assistant/messages') {
    if (status === 400) return 'Enter a question between 1 and 1,000 characters.'
    if (status === 429) return 'The Money Assistant rate limit has been reached. Please wait a moment and try again.'
    if (status === 503) return 'The Money Assistant is currently disabled or unavailable on the server.'
  }
  if (status === 429) {
    if (title === 'Demo write budget exhausted or session expired') {
      return 'Your demo session has used its 20 financial attempts. Start Fresh to request a new session; provisioning limits still apply.'
    }
    if (title === 'Demo provisioning limit reached') return 'New demo sessions are temporarily limited. Please try again later.'
  }
  return undefined
}

export class ApiError extends Error {
  constructor(public readonly status: number, detail?: string) {
    super(detail || messages[status] || 'The API could not complete the request. Please try again later.')
  }
}

// Tokens and pending idempotency keys exist only in this module's memory.
class BankingApi {
  private session: DemoSession | null = null
  private expiresAt: number | null = null
  private listeners = new Set<() => void>()
  private launchPromise: Promise<BankingSnapshot> | null = null
  private busy = false
  private intent: { fingerprint: string; key: string; committed: boolean } | null = null
  private riskIntent: { fingerprint: string; key: string } | null = null
  subscribe = (listener: () => void) => { this.listeners.add(listener); return () => { this.listeners.delete(listener) } }
  getExpiry = () => this.expiresAt
  private publish() { this.listeners.forEach(listener => listener()) }
  expire = () => { if (this.session) { this.session = null; this.intent = null; this.riskIntent = null; this.expiresAt = Math.min(this.expiresAt ?? Date.now(), Date.now()); this.publish() } }

  private async request<T>(
    path: string,
    session: DemoSession | null,
    body?: object,
    key?: string,
    method: 'GET' | 'POST' | 'PUT' = body === undefined ? 'GET' : 'POST',
  ): Promise<T> {
    let response: Response
    try {
      response = await fetch(`/api/v1/${path}`, {
        method,
        headers: {
          'X-Correlation-ID': crypto.randomUUID(),
          ...(session ? { Authorization: `Bearer ${session.accessToken}` } : {}),
          ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
          ...(key ? { 'Idempotency-Key': key } : {}),
        },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: AbortSignal.timeout(15_000),
        cache: 'no-store',
        credentials: 'omit',
      })
    } catch {
      throw new Error(key
        ? 'The API could not be reached. A financial request may have been accepted; retry the same action to reuse its idempotency key.'
        : 'The API could not be reached. Check that the local backend is running, then try again.')
    }
    if (!response.ok) {
      if (response.status === 401 && session === this.session) this.expire()
      const problem: unknown = await response.json().catch(() => null)
      throw new ApiError(response.status, problemMessage(response.status, path, problem))
    }
    return response.json() as Promise<T>
  }

  launch(): Promise<BankingSnapshot> {
    if (this.launchPromise) return this.launchPromise
    if (this.session) return this.getSnapshot()
    if (this.expiresAt !== null) return Promise.reject(new ApiError(401))
    return this.startFresh()
  }

  startFresh(): Promise<BankingSnapshot> {
    if (this.launchPromise) return this.launchPromise
    if (this.busy) return Promise.reject(new Error('Wait for the current operation to finish before starting fresh.'))
    this.launchPromise = (async () => {
      // An old session is replaced only once provisioning actually succeeds.
      const session = await this.request<DemoSession>('demo/sessions', null, {})
      if (session.accounts.length !== 2 || !Number.isFinite(Date.parse(session.expiresAt))) {
        throw new Error('The API returned an invalid demo session.')
      }
      this.session = session
      this.expiresAt = Date.parse(session.expiresAt)
      this.intent = null
      this.riskIntent = null
      this.publish()
      return this.getSnapshot()
    })().finally(() => { this.launchPromise = null })
    return this.launchPromise
  }

  private activeSession(): DemoSession {
    if (!this.session || this.expiresAt === null || Date.now() >= this.expiresAt) {
      if (this.session) this.expire()
      throw new ApiError(401)
    }
    return this.session
  }

  async getSnapshot(): Promise<BankingSnapshot> {
    const session = this.activeSession()
    const [details, statements] = await Promise.all([
      this.request<AccountDetails[]>('accounts', session),
      // A session has only 20 writes plus initial funding: 100 entries per account is sufficient.
      Promise.all(session.accounts.map(account => this.request<Statement>(`accounts/${account.accountId}/statement?page=1&pageSize=100`, session))),
    ])
    if (session !== this.session) throw new ApiError(401)
    const idOf = (uuid: string): AccountId => {
      const index = session.accounts.findIndex(account => account.accountId === uuid)
      if (index < 0) throw new Error('The API returned an account outside this session.')
      return index === 0 ? 'checking' : 'savings'
    }
    const entries = statements.flatMap(statement => statement.entries)
    const groups = new Map<string, StatementEntry[]>()
    for (const entry of entries) groups.set(entry.operationId, [...(groups.get(entry.operationId) || []), entry])
    const transactions: Transaction[] = [...groups].map<Transaction>(([id, group]) => {
      const credit = group.find(entry => entry.direction === 'Credit')
      const debit = group.find(entry => entry.direction === 'Debit')
      if (debit && !credit) {
        return {
          id,
          type: 'Transfer',
          createdAt: debit.occurredOn,
          source: idOf(debit.accountId),
          destination: null,
          amount: debit.amount,
          status: 'Completed',
        }
      }
      if (!credit || (credit.operationType === 'Transfer' && !debit)) throw new Error('The API returned an incomplete statement.')
      return {
        id, type: credit.operationType === 'Transfer' ? 'Transfer' : 'Deposit',
        createdAt: credit.occurredOn, source: debit ? idOf(debit.accountId) : null,
        destination: idOf(credit.accountId), amount: credit.amount, status: 'Completed',
      }
    }).sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt))
    return {
      // Only render balances actually returned by the authoritative account query.
      accounts: session.accounts.flatMap<Account>((account, index) => {
        const detail = details.find(item => item.accountId === account.accountId)
        if (!detail) return []
        return [{ id: idOf(account.accountId), name: account.name, number: `LF • ${account.accountId.slice(0, 8)}`,
          balance: detail.balance, accent: index === 0 ? 'blue' : 'violet' }]
      }),
      transactions,
    }
  }

  private async write(route: string, body: object): Promise<BankingSnapshot> {
    if (this.busy) throw new Error('An operation is already in progress.')
    const session = this.activeSession()
    const fingerprint = JSON.stringify({ route, body })
    if (this.intent && this.intent.fingerprint !== fingerprint) {
      throw new Error('The previous operation has an uncertain result. Retry it with the same accounts and amount before submitting a different operation.')
    }
    const intent = this.intent ?? { fingerprint, key: crypto.randomUUID(), committed: false }
    this.intent = intent
    this.busy = true
    try {
      if (!intent.committed) {
        await this.request(route, session, body, intent.key)
        intent.committed = true
      }
      try {
        const snapshot = await this.getSnapshot()
        this.intent = null
        return snapshot
      } catch {
        throw new Error('The operation was accepted, but account data could not refresh. Retry the same action to reload without posting it again.')
      }
    } catch (error) {
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) this.intent = null
      throw error
    } finally { this.busy = false }
  }

  hasPendingWrite() { return this.intent !== null }

  transfer(source: AccountId, destination: AccountId, amount: number) {
    const session = this.activeSession()
    if (source === destination) throw new ApiError(400, 'Choose different source and destination accounts.')
    if (!Number.isFinite(amount) || amount <= 0 || amount > 100) {
      throw new ApiError(400, 'Enter an amount between 0.01 and 100 demo units.')
    }
    return this.write('transfers', { sourceAccountId: session.accounts[source === 'checking' ? 0 : 1].accountId,
      destinationAccountId: session.accounts[destination === 'checking' ? 0 : 1].accountId, amount, description: 'Fictional demo transfer' })
  }
  deposit(destination: AccountId, amount: number) {
    const session = this.activeSession()
    return this.write('deposits', { accountId: session.accounts[destination === 'checking' ? 0 : 1].accountId,
      amount, description: 'Fictional demo deposit' })
  }
  askAssistant(message: string, history: AssistantHistoryItem[] = []): Promise<AssistantResponse> {
    const session = this.activeSession()
    const trimmed = message.trim()
    if (!trimmed || trimmed.length > 1000) {
      return Promise.reject(new ApiError(400, 'Enter a question between 1 and 1,000 characters.'))
    }
    return this.request<AssistantResponse>('assistant/messages', session, {
      message: trimmed,
      history: history.slice(-6),
    })
  }
  getSpendingSummary(month?: string): Promise<MonthlySpendingSummary> {
    const session = this.activeSession()
    const query = month ? `?month=${encodeURIComponent(month.trim())}` : ''
    return this.request<MonthlySpendingSummary>(`planning/spending-summary${query}`, session)
  }
  upsertMonthlyBudget(month: string, category: string, monthlyBudget: number): Promise<MonthlySpendingSummary> {
    const session = this.activeSession()
    return this.request<MonthlySpendingSummary>(
      'planning/budgets',
      session,
      { month: month.trim(), category: category.trim(), monthlyBudget },
      undefined,
      'PUT',
    )
  }
  assignTransactionCategory(operationId: string, category: string, month?: string): Promise<MonthlySpendingSummary> {
    const session = this.activeSession()
    return this.request<MonthlySpendingSummary>(
      `planning/transactions/${encodeURIComponent(operationId.trim())}/category`,
      session,
      { category: category.trim(), month: month?.trim() || null },
      undefined,
      'PUT',
    )
  }
  loadFictionalSpendingScenario(month?: string): Promise<MonthlySpendingSummary> {
    const session = this.activeSession()
    return this.request<MonthlySpendingSummary>(
      'planning/demo-scenario',
      session,
      { month: month?.trim() || null },
      undefined,
      'POST',
    )
  }

  getConfirmedTransfer(transferId: string): Promise<SimulatedCardTransactionResult['transfer']> {
    return this.request(`transfers/${encodeURIComponent(transferId)}`, this.activeSession())
  }

  async simulateCardTransaction(input: {
    amount: number
    creditCard: number
    remote: number
    hour: number
    distance: number
    merchantDescriptor?: string
  }): Promise<SimulatedCardTransactionResult> {
    if (this.busy) throw new Error('An operation is already in progress.')
    const session = this.activeSession()
    const fingerprint = JSON.stringify(input)
    if (this.riskIntent && this.riskIntent.fingerprint !== fingerprint) {
      throw new Error('The previous simulated card transaction has an uncertain result. Retry it with the same parameters before submitting a different transaction.')
    }
    const intent = this.riskIntent ?? { fingerprint, key: crypto.randomUUID() }
    this.riskIntent = intent
    this.busy = true
    try {
      const result = await this.request<SimulatedCardTransactionResult>(
        'risk/simulated-card-transactions',
        session,
        input,
        intent.key,
        'POST',
      )
      this.riskIntent = null
      return result
    } catch (error) {
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
        this.riskIntent = null
      }
      throw error
    } finally {
      this.busy = false
    }
  }

  hasPendingRiskIntent(): boolean {
    return this.riskIntent !== null
  }

  getPendingRiskIntentKey(): string | null {
    return this.riskIntent?.key ?? null
  }

  async getMyRiskAssessments(): Promise<PaymentRiskAssessment[]> {
    const session = this.activeSession()
    return this.request<PaymentRiskAssessment[]>('risk/assessments', session)
  }

  async getRiskAssessment(operationId: string): Promise<PaymentRiskAssessment> {
    const session = this.activeSession()
    return this.request<PaymentRiskAssessment>(
      `risk/assessments/${encodeURIComponent(operationId)}`,
      session,
    )
  }

  async reconcilePendingSimulatedCardTransaction(): Promise<SimulatedCardTransactionResult | null> {
    if (!this.riskIntent) return null
    if (this.busy) throw new Error('An operation is already in progress.')
    const session = this.activeSession()
    const pendingKey = this.riskIntent.key
    this.busy = true
    try {
      const reconciled = await this.request<SimulatedCardTransactionResult>(
        'risk/simulated-card-transactions/reconcile',
        session,
        undefined,
        pendingKey,
        'GET',
      )
      if (this.riskIntent?.key === pendingKey) {
        this.riskIntent = null
      }
      return reconciled
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) {
        // The original request identity (Idempotency-Key) has not committed on the server yet.
        // Preserve this.riskIntent so the user can retry safely with the exact same Idempotency-Key.
        return null
      }
      throw error
    } finally {
      this.busy = false
    }
  }

  async explainRiskAssessment(
    operationId: string,
    question?: string,
  ): Promise<AssistantResponse> {
    const session = this.activeSession()
    return this.request<AssistantResponse>(
      `risk/assessments/${encodeURIComponent(operationId)}/explain`,
      session,
      { question: question?.trim() || null },
      undefined,
      'POST',
    )
  }

  async getLedgerJournalForOperation(
    accountKey: AccountId,
    operationId: string,
  ): Promise<JournalEntryDetail | null> {
    const session = this.activeSession()
    const accountId = session.accounts[accountKey === 'checking' ? 0 : 1]?.accountId
    if (!accountId) {
      return null
    }
    const paged = await this.request<{
      items: Array<{
        journalEntryId: string
        operationId: string
      }>
    }>(`ledger/accounts/${accountId}/entries?page=1&pageSize=100`, session)
    const match = paged.items.find((entry) => entry.operationId === operationId)
    if (!match) {
      return null
    }
    return this.request<JournalEntryDetail>(
      `ledger/journal-entries/${match.journalEntryId}`,
      session,
    )
  }

  async getTransferEvidence(
    transferId: string,
    adminToken: string,
  ): Promise<TransferEvidenceBundle> {
    const res = await fetch(
      `/api/v1/investigations/transfers/${encodeURIComponent(transferId.trim())}/evidence`,
      {
        credentials: 'omit',
        cache: 'no-store',
        signal: AbortSignal.timeout(15_000),
        headers: {
          Authorization: `Bearer ${adminToken.trim()}`,
          'X-Correlation-ID': crypto.randomUUID(),
        },
      },
    )
    if (!res.ok) {
      throw new Error(this.safeHttpError(res.status, 'Could not fetch transfer evidence.'))
    }
    return (await res.json()) as TransferEvidenceBundle
  }

  private safeHttpError(status: number, fallback: string): string {
    switch (status) {
      case 400:
        return 'HTTP 400: The request parameters were rejected by the server.'
      case 401:
        return 'HTTP 401: Authentication is required or your token has expired.'
      case 403:
        return 'HTTP 403: You do not have permission to access this resource.'
      case 404:
        return 'HTTP 404: The requested record was not found.'
      case 429:
        return 'HTTP 429: Rate limit reached. Please wait a moment and retry.'
      case 503:
      case 504:
        return `HTTP ${status}: Downstream advisory service is temporarily unavailable or warming up.`
      default:
        return `HTTP ${status}: ${fallback}`
    }
  }

  private mlAuthHeaders(includeJsonContentType = false): Record<string, string> {
    const headers: Record<string, string> = {
      'X-Correlation-ID': crypto.randomUUID(),
    }
    if (includeJsonContentType) {
      headers['Content-Type'] = 'application/json'
    }
    if (this.session && this.expiresAt !== null && Date.now() < this.expiresAt) {
      headers.Authorization = `Bearer ${this.session.accessToken}`
    }
    return headers
  }

  async getMlEvaluationArtifactsWithSource(): Promise<{
    artifacts: MlEvaluationArtifacts
    source: 'live' | 'fallback'
  }> {
    try {
      const res = await fetch('/api/v1/ml/evaluation-artifacts', {
        credentials: 'omit',
        cache: 'no-store',
        signal: AbortSignal.timeout(10_000),
        headers: this.mlAuthHeaders(false),
      })
      if (res.ok) {
        return {
          artifacts: (await res.json()) as MlEvaluationArtifacts,
          source: 'live',
        }
      }
    } catch {
      // In standalone, offline, or scale-to-zero cold start: return verified bundled artifacts
    }
    return {
      artifacts: defaultEvaluationArtifacts as unknown as MlEvaluationArtifacts,
      source: 'fallback',
    }
  }

  async getMlEvaluationArtifacts(): Promise<MlEvaluationArtifacts> {
    const { artifacts } = await this.getMlEvaluationArtifactsWithSource()
    return artifacts
  }

  async predictLiveFraud(req: LiveFraudInferenceRequest): Promise<LiveFraudInferenceResponse> {
    const res = await fetch('/api/v1/ml/fraud/predict', {
      method: 'POST',
      credentials: 'omit',
      cache: 'no-store',
      signal: AbortSignal.timeout(15_000),
      headers: this.mlAuthHeaders(true),
      body: JSON.stringify(req),
    })
    if (!res.ok) {
      throw new Error(this.safeHttpError(res.status, 'ML fraud inference unavailable.'))
    }
    return (await res.json()) as LiveFraudInferenceResponse
  }

  async predictLiveAnomaly(req: LiveAnomalyInferenceRequest): Promise<LiveAnomalyInferenceResponse> {
    const res = await fetch('/api/v1/ml/anomaly/predict', {
      method: 'POST',
      credentials: 'omit',
      cache: 'no-store',
      signal: AbortSignal.timeout(15_000),
      headers: this.mlAuthHeaders(true),
      body: JSON.stringify(req),
    })
    if (!res.ok) {
      throw new Error(this.safeHttpError(res.status, 'ML anomaly inference unavailable.'))
    }
    return (await res.json()) as LiveAnomalyInferenceResponse
  }
}
export const bankingApi = new BankingApi()
