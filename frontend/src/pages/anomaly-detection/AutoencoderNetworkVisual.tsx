import React from 'react'
import { motion, useReducedMotion } from 'motion/react'
import { useMotionPaused } from '../../motion/MotionPrimitives'

interface AutoencoderNetworkVisualProps {
  reconstructionError: number
  threshold: number
  isAnomaly: boolean
  measured?: boolean
}

/**
 * Dedicated PyTorch Tabular Autoencoder Neural Network Visualization (Phase 7)
 * Inspired by luminous hourglass/bottleneck neural network topology:
 * Input (5) -> Encoder Hidden (16) -> Latent Bottleneck (4) -> Decoder Hidden (16) -> Reconstruction (5).
 * Explicitly labeled as conceptual architecture illustration alongside live MSE telemetry.
 */
export const AutoencoderNetworkVisual: React.FC<AutoencoderNetworkVisualProps> = ({
  reconstructionError,
  threshold,
  isAnomaly,
  measured = false,
}) => {
  const paused = useMotionPaused()
  const prefersReduced = useReducedMotion() || paused

  const layers = [
    { name: 'Input (5)', x: 64, count: 5, color: '#38bdf8' },
    { name: 'Encoder (16)', x: 200, count: 7, color: '#818cf8' },
    { name: 'Latent (4)', x: 340, count: 4, color: isAnomaly ? '#fb7185' : '#fb923c' },
    { name: 'Decoder (16)', x: 480, count: 7, color: '#a855f7' },
    { name: 'Output (5)', x: 616, count: 5, color: isAnomaly ? '#fb7185' : '#34d399' },
  ]

  const getNodeY = (idx: number, total: number) => {
    const span = total === 4 ? 92 : total === 5 ? 132 : 164
    const start = 110 - span / 2
    return total === 1 ? 110 : start + (idx / (total - 1)) * span
  }

  return (
    <div className="glass-card panel-card" style={{ marginBottom: '1.25rem' }}>
      <div className="panel-header">
        <div>
          <h3>PyTorch Tabular Autoencoder Topology (5 → 16 → 4 → 16 → 5)</h3>
          <span className="panel-sub">
            Trained exclusively on legitimate transactions to learn a 4D normal-spend manifold. Anomalous inputs fail to reconstruct cleanly through the bottleneck.
          </span>
        </div>
        <span className="pill-badge pill-badge--primary">Conceptual topology · hidden layers sampled for clarity</span>
      </div>

      <div
        style={{
          borderRadius: '16px',
          background:
            'radial-gradient(circle at 50% 50%, rgba(251, 146, 60, 0.14), rgba(56, 189, 248, 0.08) 45%, #060918 85%)',
          border: '1px solid rgba(167, 139, 250, 0.24)',
          padding: '0.75rem',
        }}
      >
        <svg viewBox="0 0 680 228" width="100%" height="215" role="img" aria-label="Conceptual PyTorch 5-16-4-16-5 autoencoder bottleneck architecture">
          <defs>
            <linearGradient id="aeSynapseLeft" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#38bdf8" stopOpacity="0.45" />
              <stop offset="100%" stopColor="#fb923c" stopOpacity="0.7" />
            </linearGradient>
            <linearGradient id="aeSynapseRight" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#fb923c" stopOpacity="0.7" />
              <stop offset="100%" stopColor={isAnomaly ? '#fb7185' : '#34d399'} stopOpacity="0.55" />
            </linearGradient>
          </defs>

          {/* Synaptic Connections between adjacent layers */}
          {layers.slice(0, -1).map((layer, lIdx) => {
            const nextLayer = layers[lIdx + 1]
            const grad = lIdx < 2 ? 'url(#aeSynapseLeft)' : 'url(#aeSynapseRight)'
            return Array.from({ length: layer.count }).map((_, i) =>
              Array.from({ length: nextLayer.count }).map((__, j) => {
                // Keep visual clarity by rendering clean harmonic subset of edges
                if ((i + j) % 2 !== 0 && layer.count > 5) return null
                const y1 = getNodeY(i, layer.count)
                const y2 = getNodeY(j, nextLayer.count)
                return (
                  <path
                    key={`${lIdx}-${i}-${j}`}
                    d={`M ${layer.x} ${y1} C ${(layer.x + nextLayer.x) / 2} ${y1}, ${(layer.x + nextLayer.x) / 2} ${y2}, ${nextLayer.x} ${y2}`}
                    fill="none"
                    stroke={grad}
                    strokeWidth="1.05"
                    opacity="0.52"
                  />
                )
              })
            )
          })}

          {/* Conceptual Signal Pulses traversing the hourglass bottleneck */}
          {!prefersReduced &&
            [0, 1, 2].map((p) => (
              <motion.circle
                key={p}
                r="3.8"
                fill={p === 1 ? '#fb923c' : '#38bdf8'}
                initial={{ cx: 64, cy: getNodeY(p + 1, 5) }}
                animate={{
                  cx: [64, 200, 340, 480, 616],
                  cy: [
                    getNodeY(p + 1, 5),
                    getNodeY(p + 2, 7),
                    getNodeY(p % 4, 4),
                    getNodeY(p + 2, 7),
                    getNodeY(p + 1, 5),
                  ],
                }}
                transition={{ duration: 2.6, delay: p * 0.7, repeat: Infinity, ease: 'easeInOut' }}
              />
            ))}

          {/* Neurons */}
          {layers.map((layer) => (
            <g key={layer.name}>
              {Array.from({ length: layer.count }).map((_, idx) => {
                const cy = getNodeY(idx, layer.count)
                return (
                  <circle
                    key={idx}
                    cx={layer.x}
                    cy={cy}
                    r={layer.count === 4 ? 7 : 5.5}
                    fill={layer.color}
                    stroke="#0f172a"
                    strokeWidth="1.8"
                  />
                )
              })}
              <text x={layer.x} y={214} textAnchor="middle" fill="#cbd5e1" fontSize="11" fontWeight="650">
                {layer.name}
              </text>
            </g>
          ))}
        </svg>
      </div>

      <div
        style={{
          display: 'flex',
          flexWrap: 'wrap',
          justifyContent: 'space-between',
          alignItems: 'center',
          gap: '0.75rem',
          marginTop: '0.75rem',
          fontSize: '0.82rem',
          color: '#cbd5e1',
        }}
      >
        <span>
          {measured ? "Measured Reconstruction Loss:" : "Illustrative Reconstruction Loss (not model inference):"} <strong style={{ color: isAnomaly ? '#fb7185' : '#34d399' }}>{reconstructionError.toFixed(4)} MSE</strong> (Threshold: {threshold.toFixed(4)})
        </span>
        <span style={{ color: '#94a3b8' }}>
          Activation: GELU · BatchNorm1d · 569 trainable weights
        </span>
      </div>
    </div>
  )
}
