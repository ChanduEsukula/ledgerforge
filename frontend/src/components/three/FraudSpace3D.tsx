import React, { useMemo, useState } from 'react'
import { Canvas } from '@react-three/fiber'
import { OrbitControls, Line } from '@react-three/drei'
import { useInViewport, useWebGLSupport } from './useWebGLSupport'

export interface FraudPoint3D {
  id: string
  amount: number     // X-axis: 0..500 USD
  distance: number   // Y-axis: 0..200 km
  hour: number       // Z-axis: 0..23 UTC
  riskScore: number  // 0..1
  riskBand: 'Low' | 'Medium' | 'High'
  remote: number
  creditCard: number
  source: 'session_live' | 'cardsim_reference' | 'illustrative'
}

interface FraudSpace3DProps {
  points: FraudPoint3D[]
  selectedId: string | null
  onSelect: (point: FraudPoint3D) => void
}

const BAND_COLORS: Record<'Low' | 'Medium' | 'High', string> = {
  Low: '#6ee7b7',
  Medium: '#fcd34d',
  High: '#fda4af',
}

/**
 * Deterministic linear normalization of real transaction features:
 * - X: Amount ($0..$500 -> -2.2..2.2)
 * - Y: Terminal Distance (0..200 km -> -1.5..1.5)
 * - Z: Hour of Day (0..23 UTC -> -2.0..2.0)
 */
function toCoords(p: FraudPoint3D): [number, number, number] {
  const x = (Math.min(500, Math.max(0, p.amount)) / 500) * 4.4 - 2.2
  const y = (Math.min(200, Math.max(0, p.distance)) / 200) * 3.0 - 1.5
  const z = (Math.min(23, Math.max(0, p.hour)) / 23) * 4.0 - 2.0
  return [x, y, z]
}

const FraudScatterScene: React.FC<{
  points: FraudPoint3D[]
  selectedId: string | null
  onSelect: (point: FraudPoint3D) => void
  onHover: (point: FraudPoint3D | null) => void
  autoRotate: boolean
}> = ({ points, selectedId, onSelect, onHover, autoRotate }) => {
  const [hoveredId, setHoveredId] = useState<string | null>(null)

  const gridLines = useMemo(() => {
    return {
      xAxis: [[-2.3, -1.5, -2.0], [2.3, -1.5, -2.0]] as [number, number, number][],
      yAxis: [[-2.3, -1.5, -2.0], [-2.3, 1.65, -2.0]] as [number, number, number][],
      zAxis: [[-2.3, -1.5, -2.0], [-2.3, -1.5, 2.1]] as [number, number, number][],
    }
  }, [])

  return (
    <>
      <ambientLight intensity={0.9} />
      <pointLight position={[5, 6, 5]} intensity={1.7} color="#e0e7ff" />
      <pointLight position={[-4, -3, 4]} intensity={1.15} color="#818cf8" />

      {/* Coordinate Frame Axes */}
      <Line points={gridLines.xAxis} color="#6366f1" lineWidth={1.6} transparent opacity={0.75} />
      <Line points={gridLines.yAxis} color="#38bdf8" lineWidth={1.6} transparent opacity={0.75} />
      <Line points={gridLines.zAxis} color="#c084fc" lineWidth={1.6} transparent opacity={0.75} />

      {/* Transaction Points */}
      {points.map((pt) => {
        const pos = toCoords(pt)
        const isSelected = pt.id === selectedId
        const isHovered = pt.id === hoveredId
        const baseRadius = 0.075 + (Math.min(500, pt.amount) / 500) * 0.11
        const radius = isSelected ? baseRadius * 1.45 : isHovered ? baseRadius * 1.25 : baseRadius
        const color = BAND_COLORS[pt.riskBand]

        return (
          <mesh
            key={pt.id}
            position={pos}
            onClick={(e) => {
              e.stopPropagation()
              onSelect(pt)
            }}
            onPointerOver={(e) => {
              e.stopPropagation()
              setHoveredId(pt.id)
              onHover(pt)
              document.body.style.cursor = 'pointer'
            }}
            onPointerOut={() => {
              setHoveredId(null)
              onHover(null)
              document.body.style.cursor = 'auto'
            }}
          >
            <sphereGeometry args={[radius, 18, 18]} />
            <meshStandardMaterial
              color={color}
              emissive={color}
              emissiveIntensity={isSelected || pt.riskBand === 'High' ? 1.15 : 0.6}
              roughness={0.2}
              metalness={0.25}
            />
          </mesh>
        )
      })}

      <OrbitControls
        enablePan={false}
        enableZoom={true}
        minDistance={3.2}
        maxDistance={9.5}
        autoRotate={autoRotate}
        autoRotateSpeed={0.55}
      />
    </>
  )
}

export const FraudSpace3D: React.FC<FraudSpace3DProps> = ({ points, selectedId, onSelect }) => {
  const { webglAvailable, prefersReducedMotion, markUnavailable } = useWebGLSupport()
  const { ref, inView } = useInViewport<HTMLDivElement>()
  const [hoveredPoint, setHoveredPoint] = useState<FraudPoint3D | null>(null)
  const activePoint = hoveredPoint ?? points.find((p) => p.id === selectedId) ?? points[0] ?? null

  if (!webglAvailable) {
    return (
      <div className="fraud-3d-fallback" role="region" aria-label="2D fallback transaction risk scatter">
        <p className="text-xs text-slate-300 mb-2">WebGL unavailable — showing 2D Amount vs. Distance projection:</p>
        <div className="fraud-2d-grid">
          {points.slice(0, 12).map((pt) => (
            <button
              key={pt.id}
              type="button"
              onClick={() => onSelect(pt)}
              className={`fraud-2d-chip chip--${pt.riskBand.toLowerCase()} ${selectedId === pt.id ? 'active' : ''}`}
            >
              <span>{pt.id}</span>
              <b>${pt.amount.toFixed(0)} · {(pt.riskScore * 100).toFixed(0)}%</b>
            </button>
          ))}
        </div>
      </div>
    )
  }

  return (
    <div>
      <div ref={ref} className="fraud-3d-stage" aria-label="Interactive 3D fraud transaction feature space">
        {/* Crisp Semantic HTML HUD Overlay (zero React 19 portal unmount warnings) */}
        <div className="fraud-3d-hud">
          <div className="fraud-3d-axes-legend">
            <span style={{ color: '#e2e8f0' }}>X: Amount ($0–$500)</span>
            <span style={{ color: '#2dd4a3' }}>Y: Distance (0–200 km)</span>
            <span style={{ color: '#94a3b8' }}>Z: Hour (00–23 UTC)</span>
          </div>
          {activePoint && (
            <div className="tooltip-3d">
              <strong>{activePoint.id}</strong>
              <span>
                ${activePoint.amount.toFixed(0)} · {activePoint.distance.toFixed(0)}km · {String(activePoint.hour).padStart(2, '0')}:00 UTC
              </span>
              <span>
                {activePoint.source === "illustrative" ? "Illustrative score:" : "Risk:"} {(activePoint.riskScore * 100).toFixed(1)}% ({activePoint.riskBand})
              </span>
            </div>
          )}
        </div>

        <Canvas
          dpr={[1, 1.5]}
        camera={{ position: [4.2, 2.3, 4.6], fov: 44 }}
        frameloop={inView && !prefersReducedMotion ? 'always' : 'demand'}
        gl={{ antialias: true, alpha: true }}
        onCreated={({ gl }) => {
          gl.domElement.addEventListener('webglcontextlost', (e) => {
            e.preventDefault()
            markUnavailable()
          })
        }}
      >
        <FraudScatterScene
          points={points}
          selectedId={selectedId}
          onSelect={onSelect}
          onHover={setHoveredPoint}
          autoRotate={inView && !prefersReducedMotion}
        />
        </Canvas>
      </div>
      <details className="fraud-3d-a11y-drawer">
        <summary>Inspect points without 3D</summary>
        <div className="fraud-2d-grid" style={{ marginTop: '0.65rem' }}>
          {points.map((pt) => (
            <button
              type="button"
              key={pt.id}
              onClick={() => onSelect(pt)}
              aria-pressed={selectedId === pt.id}
              className={`fraud-2d-chip chip--${pt.riskBand.toLowerCase()}`}
            >
              {pt.id} · ${pt.amount.toFixed(2)} · {pt.distance.toFixed(1)} km · {pt.riskBand} ({pt.source === 'illustrative' ? 'illustrative' : 'API'})
            </button>
          ))}
        </div>
      </details>
    </div>
  )
}

export default FraudSpace3D
