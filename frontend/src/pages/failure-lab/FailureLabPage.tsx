import React from 'react'
import { FailureSimulationLab } from '../../components/FailureSimulationLab'
import styles from './FailureLabPage.module.css'

export const FailureLabPage: React.FC = () => (
  <section className={styles.pageContainer} aria-label="Failure Simulation Lab workspace">
    <FailureSimulationLab />
  </section>
)
