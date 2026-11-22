import React from 'react'
import { FraudIntelligenceDashboard } from '../../components/FraudIntelligenceDashboard'
import type { PaymentRiskAssessment, Transaction } from '../../services/bankingApi'
import styles from './FraudIntelligencePage.module.css'

export interface FraudIntelligencePageProps {
  assessments: PaymentRiskAssessment[]
  transactions: Transaction[]
  onInspectTransaction?: (transactionId: string) => void
}

export const FraudIntelligencePage: React.FC<FraudIntelligencePageProps> = (props) => (
  <section className={styles.pageContainer} aria-label="Fraud Intelligence workspace">
    <FraudIntelligenceDashboard {...props} />
  </section>
)
