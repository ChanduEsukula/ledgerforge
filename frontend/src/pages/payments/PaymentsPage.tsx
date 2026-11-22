import type { FormEvent } from 'react'
import type { Account, AccountId } from '../../services/bankingApi'
import { PaymentTransferGraphic } from '../../components/PaymentTransferGraphic'
import { Button, Field, Icon, formatCurrencyUsd } from '../../components/ui/Primitives'
import styles from './PaymentsPage.module.css'

type TransferDraft = { source: AccountId; destination: AccountId; amount: string }
type DepositDraft = { destination: AccountId; amount: string }
interface Props {
  accounts: Account[]; source: AccountId | ''; destination: AccountId | ''; depositDestination: AccountId | ''
  transfer: TransferDraft; deposit: DepositDraft
  onTransferChange: (value: TransferDraft) => void; onDepositChange: (value: DepositDraft) => void
  onTransferSubmit: (event: FormEvent) => void; onDepositSubmit: (event: FormEvent) => void
  submitting: 'transfer' | 'deposit' | ''; loading: boolean
  outcome: 'idle' | 'completed' | 'rejected' | 'uncertain'
  confirmed: { amount: string; source: AccountId; destination: AccountId; receiptId?: string } | null
  statusMessage: string; paused: boolean; onInspect: (id: string) => void
}

/** Presentation only: all posting, exact-key recovery and authoritative snapshots remain in the existing controller/client. */
export function PaymentsPage(p: Props) {
  const busy = Boolean(p.submitting)
  const destinations = p.accounts.filter(account => account.id !== p.source)
  const account = (id: AccountId | '') => p.accounts.find(item => item.id === id)
  return (
    <section className={styles.workspace} aria-label="Transfer and deposit workspace">
      <div className={styles.balances} aria-label="Server-returned account balances">
        {p.accounts.map(item => <div key={item.id} className={`account-card ${styles.miniBalance}`}>
          <span>{item.name}</span><strong>{formatCurrencyUsd(item.balance)} <small>USD</small></strong>
          <small>Latest account response</small>
        </div>)}
      </div>
      <div className={styles.columns}>
        <form className={styles.transferCard} onSubmit={p.onTransferSubmit}>
          <header className={styles.heading}>
            <span className={styles.icon}><Icon name="transfer" /></span>
            <div><span className={styles.eyebrow}>ACCOUNT TO ACCOUNT</span><h2>Simulated transfer</h2><p>A clear path. One server-confirmed outcome.</p></div>
          </header>
          <fieldset disabled={busy || p.loading} className={styles.fields}>
            <legend className={styles.srOnly}>Transfer details</legend>
            <div className={styles.accountFields}>
              <Field label="From account"><select value={p.source} onChange={e => p.onTransferChange({ ...p.transfer, source: e.target.value as AccountId,
                destination: p.accounts.find(a => a.id !== e.target.value)?.id ?? p.transfer.destination })}>
                {p.accounts.map(a => <option key={a.id} value={a.id}>{a.name}</option>)}
              </select></Field>
              <span className={styles.direction} aria-hidden="true"><Icon name="arrow" /></span>
              <Field label="To account"><select value={p.destination} disabled={!destinations.length} onChange={e => p.onTransferChange({ ...p.transfer, destination: e.target.value as AccountId })}>
                {!destinations.length && <option value="">No other account available</option>}
                {destinations.map(a => <option key={a.id} value={a.id}>{a.name}</option>)}
              </select></Field>
            </div>
            <Field label="Amount"><div className={styles.amountInput}>
              <span aria-hidden="true">$</span><input aria-label="Transfer amount" type="number" min="0.01" max="100" step="0.01" required placeholder="0.00" value={p.transfer.amount}
                onChange={e => p.onTransferChange({ ...p.transfer, amount: e.target.value })} /><span>USD</span>
            </div></Field>
            <small className={styles.hint}>Fictional USD · 0.01–100 per operation</small>
          </fieldset>
          <PaymentTransferGraphic sourceName={account(p.confirmed?.source ?? p.source)?.name ?? 'Source account'}
            destinationName={account(p.confirmed?.destination ?? p.destination)?.name ?? 'Destination account'}
            amountFormatted={`${Number((p.confirmed?.amount ?? p.transfer.amount) || 0).toFixed(2)} USD`}
            state={p.submitting === 'transfer' ? 'submitting' : p.outcome} statusMessage={p.statusMessage} receiptId={p.confirmed?.receiptId}
            sourceBalance={account(p.confirmed?.source ?? p.source)?.balance} destinationBalance={account(p.confirmed?.destination ?? p.destination)?.balance} paused={p.paused} />
          {!p.destination && <p role="status">No other account is available for this transfer.</p>}
          <Button disabled={busy || p.loading || !p.destination} type="submit">
            {p.submitting === 'transfer' ? 'Processing simulated transfer…' : 'Submit simulated transfer'}<Icon name="arrow" size={17} />
          </Button>
          {p.confirmed?.receiptId && <button type="button" className={styles.inspect} onClick={() => p.onInspect(p.confirmed!.receiptId!)}>Inspect confirmed transaction <Icon name="arrow" size={16} /></button>}
          <p className={styles.hint}><Icon name="shield" size={15} /> Fictional funds only. No real money moves.</p>
        </form>
        <aside className={styles.sideColumn}>
          <form className={styles.depositCard} onSubmit={p.onDepositSubmit}>
            <header className={styles.heading}><span className={styles.icon}><Icon name="deposit" /></span><div><span className={styles.eyebrow}>ADD TO YOUR SANDBOX</span><h2>Simulated deposit</h2><p>Fund an account independently.</p></div></header>
            <fieldset disabled={busy || p.loading} className={styles.fields}>
              <legend className={styles.srOnly}>Deposit details</legend>
              <Field label="Deposit to"><select value={p.depositDestination} onChange={e => p.onDepositChange({ ...p.deposit, destination: e.target.value as AccountId })}>
                {p.accounts.map(a => <option key={a.id} value={a.id}>{a.name}</option>)}
              </select></Field>
              <Field label="Amount"><div className={styles.amountInput}><span aria-hidden="true">$</span><input aria-label="Deposit amount" type="number" min="0.01" max="100" step="0.01" required placeholder="0.00" value={p.deposit.amount}
                onChange={e => p.onDepositChange({ ...p.deposit, amount: e.target.value })} /><span>USD</span></div></Field>
            </fieldset>
            <Button disabled={busy || p.loading || !p.depositDestination} type="submit" variant="secondary">{p.submitting === 'deposit' ? 'Adding fictional funds…' : 'Submit simulated deposit'}<Icon name="deposit" size={17} /></Button>
            <p className={styles.hint}>Maximum 100 USD per operation. The server enforces the session's 20-attempt budget.</p>
          </form>
          <section className={styles.guardrails} aria-label="Transfer safety boundaries">
            <span className={styles.eyebrow}>BUILT FOR CERTAINTY</span><h3>Watch the state.<br />Trust the receipt.</h3>
            <ol><li><b>Submit once</b><span>Your original request key stays in this tab.</span></li><li><b>Wait for the server</b><span>Motion is indeterminate until the API confirms.</span></li><li><b>Inspect the result</b><span>Balances and history come from .NET.</span></li></ol>
          </section>
        </aside>
      </div>
    </section>
  )
}
