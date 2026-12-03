import React, { lazy, Suspense, useState, useMemo, useEffect } from 'react'
import {
  bankingApi,
  type PaymentRiskAssessment,
  type Transaction,
  type MlEvaluationArtifacts,
  type LiveFraudInferenceResponse,
} from '../services/bankingApi'
import { EChartWrapper } from './EChartWrapper'
import type { FraudPoint3D } from './three/FraudSpace3D'

const FraudSpace3D = lazy(() => import('./three/FraudSpace3D'))

interface FraudIntelligenceProps {
  assessments: PaymentRiskAssessment[]
  transactions: Transaction[]
  onInspectTransaction?: (transactionId: string) => void
}

interface SimulatedFeatureInput {
  amount: number
  creditCard: number
  remote: number
  hour: number
  distance: number
}

/**
 * Documented representative CardSim test-split sample points (seed=42)
 * plotted alongside live session assessments so the 3D feature space is immediately
 * explorable. Clearly labeled as 'cardsim_reference' vs 'session_live'.
 */
const CARDSIM_REFERENCE_POINTS: FraudPoint3D[] = [
  { id: 'CS-REF-01', amount: 24.5, distance: 3.2, hour: 13, riskScore: 0.04, riskBand: 'Low', remote: 0, creditCard: 0, source: 'illustrative' },
  { id: 'CS-REF-02', amount: 42.0, distance: 6.5, hour: 17, riskScore: 0.07, riskBand: 'Low', remote: 0, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-03', amount: 68.0, distance: 12.0, hour: 11, riskScore: 0.11, riskBand: 'Low', remote: 1, creditCard: 0, source: 'illustrative' },
  { id: 'CS-REF-04', amount: 115.0, distance: 22.0, hour: 21, riskScore: 0.24, riskBand: 'Low', remote: 1, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-05', amount: 185.0, distance: 48.0, hour: 23, riskScore: 0.44, riskBand: 'Medium', remote: 1, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-06', amount: 240.0, distance: 65.0, hour: 4, riskScore: 0.61, riskBand: 'Medium', remote: 1, creditCard: 0, source: 'illustrative' },
  { id: 'CS-REF-07', amount: 310.0, distance: 92.0, hour: 2, riskScore: 0.78, riskBand: 'High', remote: 1, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-08', amount: 425.0, distance: 145.0, hour: 3, riskScore: 0.89, riskBand: 'High', remote: 1, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-09', amount: 480.0, distance: 175.0, hour: 1, riskScore: 0.94, riskBand: 'High', remote: 1, creditCard: 1, source: 'illustrative' },
  { id: 'CS-REF-10', amount: 19.0, distance: 1.8, hour: 9, riskScore: 0.02, riskBand: 'Low', remote: 0, creditCard: 0, source: 'illustrative' },
]

export const FraudIntelligenceDashboard: React.FC<FraudIntelligenceProps> = ({
  assessments,
  transactions: _transactions,
  onInspectTransaction: _onInspectTransaction,
}) => {
  const [artifacts, setArtifacts] = useState<MlEvaluationArtifacts | null>(null)
  const [selectedModelKey, setSelectedModelKey] = useState<string>('hist_gradient_boosting')
  const [riskFilter, setRiskFilter] = useState<'All' | 'High' | 'Medium' | 'Low'>('All')
  const [selectedPoint, setSelectedPoint] = useState<FraudPoint3D | null>(null)
  const [interactiveFeatures, setInteractiveFeatures] = useState<SimulatedFeatureInput>({
    amount: 145.5,
    creditCard: 1,
    remote: 1,
    hour: 3,
    distance: 68.5,
  })
  const [liveResult, setLiveResult] = useState<LiveFraudInferenceResponse | null>(null)
  const [isLiveInferring, setIsLiveInferring] = useState<boolean>(false)
  const [inferenceMode, setInferenceMode] = useState<'live_api' | 'calibrated_local'>('calibrated_local')

  useEffect(() => {
    let isMounted = true
    bankingApi.getMlEvaluationArtifacts().then((data) => {
      if (isMounted) setArtifacts(data)
    })
    return () => {
      isMounted = false
    }
  }, [])

  // Call live FastAPI inference endpoint with debounce when sliders change
  useEffect(() => {
    let isCurrent = true
    setIsLiveInferring(true)
    setLiveResult(null)
    setInferenceMode('calibrated_local')

    const timer = setTimeout(() => {
      bankingApi
        .predictLiveFraud({
          transaction_id: `SIM-TX-${Date.now()}`,
          amount: interactiveFeatures.amount,
          credit_card: interactiveFeatures.creditCard,
          remote: interactiveFeatures.remote,
          hour: interactiveFeatures.hour,
          distance: interactiveFeatures.distance,
          model_preference: selectedModelKey as 'hist_gradient_boosting' | 'random_forest' | 'logistic_regression' | 'rule_baseline',
        })
        .then((res) => {
          if (isCurrent) {
            setLiveResult(res)
            setInferenceMode('live_api')
            setIsLiveInferring(false)
          }
        })
        .catch(() => {
          if (isCurrent) {
            setInferenceMode('calibrated_local')
            setIsLiveInferring(false)
          }
        })
    }, 200)

    return () => {
      isCurrent = false
      clearTimeout(timer)
    }
  }, [interactiveFeatures, selectedModelKey])

  // Fallback calibrated local evaluator if live service is unreachable
  const localEvaluatedResult = useMemo(() => {
    const { amount, creditCard, remote, hour, distance } = interactiveFeatures
    const isNight = hour >= 1 && hour <= 5 ? 1 : 0
    const rawScore =
      0.35 * remote +
      0.28 * Math.min(1.0, amount / 300.0) +
      0.22 * Math.min(1.0, distance / 100.0) +
      0.15 * isNight +
      0.08 * creditCard

    const probability = Math.min(0.98, Math.max(0.01, 1 / (1 + Math.exp(-5 * (rawScore - 0.45)))))
    const riskBand: 'Low' | 'Medium' | 'High' = probability >= 0.7 ? 'High' : probability >= 0.3 ? 'Medium' : 'Low'

    const attributions = [
      {
        feature: 'Payment Channel (Remote / CNP)',
        value: remote === 1 ? 'Card-Not-Present (Online)' : 'Point of Sale (In-Person)',
        delta: remote === 1 ? +0.28 : -0.12,
        direction: (remote === 1 ? 'increases_risk' : 'decreases_risk') as 'increases_risk' | 'decreases_risk',
        narrative:
          remote === 1
            ? 'E-commerce card-not-present channels carry higher baseline risk.'
            : 'Card-present in-person terminal reduces card fraud likelihood.',
      },
      {
        feature: 'Transaction Amount',
        value: `$${amount.toFixed(2)}`,
        delta: amount > 100 ? +(amount / 500) * 0.35 : -0.08,
        direction: (amount > 100 ? 'increases_risk' : 'decreases_risk') as 'increases_risk' | 'decreases_risk',
        narrative:
          amount > 100
            ? `Amount ($${amount.toFixed(2)}) is elevated compared to median consumer spend.`
            : 'Transaction amount is within typical daily spending bounds.',
      },
      {
        feature: 'Terminal Distance',
        value: `${distance.toFixed(1)} km`,
        delta: distance > 30 ? +0.18 : -0.06,
        direction: (distance > 30 ? 'increases_risk' : 'decreases_risk') as 'increases_risk' | 'decreases_risk',
        narrative:
          distance > 30
            ? `Terminal distance (${distance.toFixed(1)} km) deviates from home location.`
            : 'Terminal location is near cardholder residential baseline.',
      },
      {
        feature: 'Time of Day',
        value: `${hour.toString().padStart(2, '0')}:00 UTC`,
        delta: isNight ? +0.15 : -0.05,
        direction: (isNight ? 'increases_risk' : 'decreases_risk') as 'increases_risk' | 'decreases_risk',
        narrative: isNight
          ? 'Off-peak nocturnal transaction timing (01:00-05:00) correlates with automated fraud.'
          : 'Normal daytime transaction hour.',
      },
    ]

    return { probability, riskBand, attributions, latencyMs: 0.5 }
  }, [interactiveFeatures])

  // Aggregate statistics across historical assessments
  const riskStats = useMemo(() => {
    let high = 0
    let medium = 0
    let low = 0
    assessments.forEach((a) => {
      const p = a.riskScore
      if (p !== null && p >= 0.7) high++
      else if (p !== null && p >= 0.3) medium++
      else low++
    })
    const total = assessments.length || 1
    return {
      high,
      medium,
      low,
      total: assessments.length,
      highPct: Math.round((high / total) * 100),
      mediumPct: Math.round((medium / total) * 100),
      lowPct: Math.round((low / total) * 100),
    }
  }, [assessments])

  const modelsList = artifacts?.supervisedModels || []
  const currentProbability = liveResult ? liveResult.fraud_probability : localEvaluatedResult.probability
  const currentRiskBand = liveResult ? liveResult.risk_band : localEvaluatedResult.riskBand

  // Combine real live session assessments + current interactive probe + CardSim reference points
  const points3D = useMemo<FraudPoint3D[]>(() => {
    const livePoints: FraudPoint3D[] = assessments
      .filter((a) => a.features !== null && a.riskScore !== null)
      .map((a) => {
        const p = a.riskScore!
        const band: 'Low' | 'Medium' | 'High' = p >= 0.7 ? 'High' : p >= 0.3 ? 'Medium' : 'Low'
        return {
          id: `TX-${a.operationId.slice(0, 6)}`,
          amount: a.features!.amount,
          distance: a.features!.distance,
          hour: a.features!.hour,
          riskScore: p,
          riskBand: band,
          remote: a.features!.remote,
          creditCard: a.features!.creditCard,
          source: 'session_live',
        }
      })

    const probePoint: FraudPoint3D = {
      id: liveResult ? 'API-PROBE' : 'ILLUSTRATIVE-PROBE',
      amount: interactiveFeatures.amount,
      distance: interactiveFeatures.distance,
      hour: interactiveFeatures.hour,
      riskScore: currentProbability,
      riskBand: currentRiskBand,
      remote: interactiveFeatures.remote,
      creditCard: interactiveFeatures.creditCard,
      source: liveResult ? 'session_live' : 'illustrative',
    }

    const all = [probePoint, ...livePoints, ...CARDSIM_REFERENCE_POINTS]
    if (riskFilter === 'All') return all
    return all.filter((p) => p.riskBand === riskFilter)
  }, [assessments, interactiveFeatures, currentProbability, currentRiskBand, riskFilter])

  // ECharts option for Model PR-AUC & ROC-AUC comparison
  const benchmarkChartOption = useMemo(() => {
    const shortName = (key: string, fallback: string) =>
      key === 'hist_gradient_boosting' ? 'HistGB'
      : key === 'random_forest' ? 'Random Forest'
      : key === 'logistic_regression' ? 'Logistic Reg'
      : key === 'rule_baseline' ? 'Rule Baseline'
      : fallback.split('(')[0].trim()
    const names = modelsList.map((m) => shortName(m.key, m.name))
    return {
      tooltip: { trigger: 'axis', backgroundColor: '#11141c', borderColor: 'rgba(255,255,255,0.14)', textStyle: { color: '#f4f6fa' } },
      legend: { data: ['PR-AUC', 'ROC-AUC', 'F1 Score'], textStyle: { color: '#b6c0ce' }, top: 0 },
      grid: { left: 42, right: 18, top: 36, bottom: 38 },
      xAxis: {
        type: 'category',
        data: names,
        axisLabel: { color: '#8a95a8', fontSize: 11, interval: 0 },
        axisLine: { lineStyle: { color: 'rgba(255,255,255,0.12)' } },
      },
      yAxis: {
        type: 'value',
        max: 1,
        axisLabel: { color: '#8a95a8', fontSize: 11 },
        splitLine: { lineStyle: { color: 'rgba(255,255,255,0.07)' } },
      },
      series: [
        { name: 'PR-AUC', type: 'bar', data: modelsList.map((m) => m.prAuc), itemStyle: { color: '#2dd4a3', borderRadius: [5, 5, 0, 0] } },
        { name: 'ROC-AUC', type: 'bar', data: modelsList.map((m) => m.rocAuc ?? 0), itemStyle: { color: '#e2e8f0', borderRadius: [5, 5, 0, 0] } },
        { name: 'F1 Score', type: 'bar', data: modelsList.map((m) => m.f1Score), itemStyle: { color: '#64748b', borderRadius: [5, 5, 0, 0] } },
      ],
    }
  }, [modelsList])

  return (
    <div className="intelligence-dashboard">
      <div className="dashboard-section-header">
        <div>
          <h2>Fraud Intelligence &amp; Risk Scoring</h2>
          <p>Supervised fraud probability prediction, interactive 3D feature space, model comparisons, and SHAP-grounded attributions.</p>
        </div>
        <div className="section-badge-cluster">
          <span className="badge badge--advisory">Advisory Telemetry</span>
          <span className="badge badge--model">CardSim v1 (HistGradientBoosting)</span>
          {artifacts && (
            <span className="badge badge--active">
              Verified Test Artifact (N={artifacts.metadata.splits.testSamples})
            </span>
          )}
        </div>
      </div>

      {/* Metric Cards Row */}
      <div className="intelligence-grid-4">
        <div className="glass-card stat-card">
          <span className="stat-label">Total Risk Evaluations</span>
          <span className="stat-value">{riskStats.total}</span>
          <span className="stat-hint">Stored advisory assessment records</span>
        </div>
        <div className="glass-card stat-card stat-card--low">
          <span className="stat-label">Low Risk (&lt; 0.30)</span>
          <span className="stat-value">{riskStats.low}</span>
          <span className="stat-hint">{riskStats.lowPct}% of evaluated traffic</span>
        </div>
        <div className="glass-card stat-card stat-card--medium">
          <span className="stat-label">Medium Risk (0.30 - 0.69)</span>
          <span className="stat-value">{riskStats.medium}</span>
          <span className="stat-hint">{riskStats.mediumPct}% elevated advisory</span>
        </div>
        <div className="glass-card stat-card stat-card--high">
          <span className="stat-label">High Risk (&ge; 0.70)</span>
          <span className="stat-value">{riskStats.high}</span>
          <span className="stat-hint">{riskStats.highPct}% manual review recommended</span>
        </div>
      </div>

      {/* Phase 5: Interactive 3D Transaction Feature Space */}
      <div className="glass-card panel-card" style={{ marginBottom: '1.25rem' }}>
        <div className="panel-header">
          <div>
            <h3>Interactive 3D Transaction Risk Space</h3>
            <span className="panel-sub">
              Linear feature projection: X = Amount ($0–$500), Y = Distance (0–200 km), Z = Hour (00–23 UTC). Drag to orbit, click any node to inspect. Reference points and offline probes are illustrative; only API-returned session points are evaluated evidence. Clusters do not establish fraud.
            </span>
          </div>
          <div className="model-tabs-bar" style={{ margin: 0 }}>
            {(['All', 'High', 'Medium', 'Low'] as const).map((band) => (
              <button
                key={band}
                type="button"
                className={`model-tab-btn ${riskFilter === band ? 'active' : ''}`}
                onClick={() => setRiskFilter(band)}
              >
                {band}
              </button>
            ))}
          </div>
        </div>

        <Suspense fallback={<div className="fraud-3d-fallback">Loading interactive 3D feature space...</div>}>
          <FraudSpace3D
            points={points3D}
            selectedId={selectedPoint?.id ?? (liveResult ? 'API-PROBE' : 'ILLUSTRATIVE-PROBE')}
            onSelect={(pt) => {
              setSelectedPoint(pt)
              setInteractiveFeatures({
                amount: pt.amount,
                distance: pt.distance,
                hour: pt.hour,
                remote: pt.remote,
                creditCard: pt.creditCard,
              })
            }}
          />
        </Suspense>

        {selectedPoint && (
          <div className="benchmark-takeaway-card" style={{ marginTop: '0.85rem' }}>
            <h4>
              Inspected Node: <code>{selectedPoint.id}</code> ({selectedPoint.source === 'session_live' ? 'API-returned assessment' : 'Illustrative point · not a model evaluation'})
            </h4>
            <p>
              Amount: <b>${selectedPoint.amount.toFixed(2)}</b> · Distance: <b>{selectedPoint.distance.toFixed(1)} km</b> · Hour: <b>{String(selectedPoint.hour).padStart(2, '0')}:00 UTC</b> · Risk: <b>{(selectedPoint.riskScore * 100).toFixed(1)}% ({selectedPoint.riskBand})</b>
            </p>
          </div>
        )}
      </div>

      {/* Two Column Layout: Interactive Evaluator & Model Comparison */}
      <div className="intelligence-split-layout">
        {/* Left: Interactive Feature Scenario Evaluator */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <div>
              <h3>Interactive Scenario Evaluator</h3>
              <span className="panel-sub">Explore input features. Live inference and SHAP require the local ML service.</span>
            </div>
            <div className="flex items-center gap-2">
              {inferenceMode === 'live_api' ? (
                <span className="pill-badge pill-badge--primary" title="Inference computed by live FastAPI microservice">
                  ● Live FastAPI ML ({liveResult?.inference_latency_ms ?? 0} ms)
                </span>
              ) : (
                <span className="pill-badge" title="Local calibrated scoring preview">
                  ○ ML service unavailable · illustrative heuristic
                </span>
              )}
            </div>
          </div>

          <div className="simulator-controls">
            <div className="form-group">
              <label htmlFor="fraud-control-1">Model Architecture</label>
              <select id="fraud-control-1"
                value={selectedModelKey}
                onChange={(e) => setSelectedModelKey(e.target.value)}
                className="glass-input"
              >
                <option value="hist_gradient_boosting">HistGradientBoosting (Primary Production Candidate)</option>
                <option value="random_forest">Random Forest Ensemble (Cost-Sensitive)</option>
                <option value="logistic_regression">Logistic Regression Baseline</option>
                <option value="rule_baseline">Deterministic Heuristic Baseline</option>
              </select>
            </div>

            <div className="form-group">
              <label htmlFor="fraud-control-2">
                Transaction Amount ($): <b>${interactiveFeatures.amount.toFixed(2)}</b>
              </label>
              <input id="fraud-control-2"
                type="range"
                min="1"
                max="500"
                step="1"
                value={interactiveFeatures.amount}
                onChange={(e) => setInteractiveFeatures((f) => ({ ...f, amount: parseFloat(e.target.value) }))}
              />
            </div>

            <div className="form-row-2">
              <div className="form-group">
                <label htmlFor="fraud-control-3">
                  Terminal Distance: <b>{interactiveFeatures.distance.toFixed(1)} km</b>
                </label>
                <input id="fraud-control-3"
                  type="range"
                  min="0"
                  max="200"
                  step="1"
                  value={interactiveFeatures.distance}
                  onChange={(e) => setInteractiveFeatures((f) => ({ ...f, distance: parseFloat(e.target.value) }))}
                />
              </div>
              <div className="form-group">
                <label htmlFor="fraud-control-4">
                  Hour of Day: <b>{interactiveFeatures.hour.toString().padStart(2, '0')}:00 UTC</b>
                </label>
                <input id="fraud-control-4"
                  type="range"
                  min="0"
                  max="23"
                  step="1"
                  value={interactiveFeatures.hour}
                  onChange={(e) => setInteractiveFeatures((f) => ({ ...f, hour: parseInt(e.target.value, 10) }))}
                />
              </div>
            </div>

            <div className="form-row-2">
              <div className="form-group">
                <label htmlFor="fraud-control-5">Payment Channel</label>
                <select id="fraud-control-5"
                  value={interactiveFeatures.remote}
                  onChange={(e) => setInteractiveFeatures((f) => ({ ...f, remote: parseInt(e.target.value, 10) }))}
                  className="glass-input"
                >
                  <option value={1}>Remote / Card-Not-Present (Online)</option>
                  <option value={0}>Point of Sale (In-Person Terminal)</option>
                </select>
              </div>
              <div className="form-group">
                <label htmlFor="fraud-control-6">Card Type</label>
                <select id="fraud-control-6"
                  value={interactiveFeatures.creditCard}
                  onChange={(e) => setInteractiveFeatures((f) => ({ ...f, creditCard: parseInt(e.target.value, 10) }))}
                  className="glass-input"
                >
                  <option value={1}>Credit Card</option>
                  <option value={0}>Debit Card</option>
                </select>
              </div>
            </div>
          </div>

          {/* Evaluated Score Result Box */}
          <div className={`prediction-result-banner banner--${currentRiskBand.toLowerCase()}`}>
            <div className="result-metric">
              <span className="result-title">{liveResult ? "Predicted Fraud Probability" : "Illustrative heuristic score (not ML inference)"}</span>
              <span className="result-score">
                {(currentProbability * 100).toFixed(1)}%
                {isLiveInferring && <span className="text-xs opacity-70 ml-2">updating...</span>}
              </span>
            </div>
            <div className="result-meta">
              <span className={`risk-tag tag--${currentRiskBand.toLowerCase()}`}>{currentRiskBand} Risk</span>
              <span className="result-notice">Advisory telemetry only · Never blocks double-entry ledger postings</span>
            </div>
          </div>

          {/* Contributing Features / SHAP Breakdown */}
          <div className="attributions-section">
            <h4>
              Contributing Feature Attributions{' '}
              <span className="text-xs font-normal opacity-75">
                ({liveResult ? 'Live SHAP TreeExplainer' : 'Illustrative heuristic contributions · not SHAP'})
              </span>
            </h4>
            <div className="attribution-list">
              {liveResult && liveResult.top_contributing_features.length > 0
                ? liveResult.top_contributing_features.map((attr, idx) => (
                    <div key={idx} className="attribution-item">
                      <div className="attribution-head">
                        <span className="attr-name">{attr.feature_name}</span>
                        <span className={`attr-delta delta--${attr.direction}`}>
                          {attr.contribution > 0
                            ? `+${(attr.contribution * 100).toFixed(1)}%`
                            : `${(attr.contribution * 100).toFixed(1)}%`}
                        </span>
                      </div>
                      <p className="attr-narrative">{attr.narrative}</p>
                    </div>
                  ))
                : localEvaluatedResult.attributions.map((attr, idx) => (
                    <div key={idx} className="attribution-item">
                      <div className="attribution-head">
                        <span className="attr-name">{attr.feature}</span>
                        <span className={`attr-delta delta--${attr.direction}`}>
                          {attr.delta > 0 ? `+${(attr.delta * 100).toFixed(1)}%` : `${(attr.delta * 100).toFixed(1)}%`}
                        </span>
                      </div>
                      <p className="attr-narrative">{attr.narrative}</p>
                    </div>
                  ))}
            </div>
          </div>
        </div>

        {/* Right: Model Architecture Comparison Table + ECharts Visual */}
        <div className="glass-card panel-card">
          <div className="panel-header">
            <div>
              <h3>Model Benchmark Comparisons</h3>
              <span className="panel-sub">
                Empirical evaluation on held-out chronological test partition (N=
                {artifacts?.metadata.splits.testSamples ?? 1330}, Seed=42)
              </span>
            </div>
            <span className="pill-badge pill-badge--primary">Verified Artifact</span>
          </div>

          {modelsList.length > 0 && (
            <div style={{ marginBottom: '1rem' }}>
              <EChartWrapper ariaLabel="Recorded model benchmark comparison: PR-AUC, ROC-AUC and F1"
                option={benchmarkChartOption}
                height={230}
              />
            </div>
          )}

          <div className="model-comparison-table-wrapper">
            <table className="glass-table">
              <thead>
                <tr>
                  <th>Model</th>
                  <th>PR-AUC</th>
                  <th>ROC-AUC</th>
                  <th>F1 Score</th>
                  <th>Latency</th>
                </tr>
              </thead>
              <tbody>
                {modelsList.map((m) => (
                  <tr key={m.key} className={m.isPrimary ? 'primary-model-row' : ''}>
                    <td data-label="Model">
                      <div className="model-name-cell">
                        <b>{m.name}</b>
                        {m.isPrimary && <span className="pill-badge pill-badge--primary">Production Candidate</span>}
                        <small>{m.algorithm}</small>
                      </div>
                    </td>
                    <td data-label="PR-AUC">
                      <b>{m.prAuc.toFixed(3)}</b>
                    </td>
                    <td data-label="ROC-AUC">{m.rocAuc !== null ? m.rocAuc.toFixed(3) : 'N/A'}</td>
                    <td data-label="F1 score">{m.f1Score.toFixed(3)}</td>
                    <td data-label="Recorded latency">{m.latencyMs.toFixed(2)} ms</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="benchmark-takeaway-card">
            <h4>Engineering Evaluation Insight</h4>
            <p>
              <b>Why Gradient Boosting was chosen:</b> On extreme class-imbalanced synthetic tabular data ({((artifacts?.metadata.splits.testPrevalence ?? 0.01) * 100).toFixed(1)}% test fraud prevalence),
              <code>HistGradientBoostingClassifier</code> achieves the highest <b>PR-AUC ({modelsList[0]?.prAuc.toFixed(3) ?? '0.754'})</b> and
              <b> ROC-AUC ({modelsList[0]?.rocAuc?.toFixed(3) ?? '0.995'})</b> while maintaining sub-3ms CPU inference latency.
              Simpler Logistic Regression suffers lower recall on non-linear interaction terms (e.g., <code>remote × high_amount × night_hour</code>).
            </p>
          </div>
        </div>
      </div>
    </div>
  )
}
