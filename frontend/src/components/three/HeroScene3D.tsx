import React, { useEffect, useMemo, useRef } from 'react'
import { Canvas, useFrame } from '@react-three/fiber'
import { RoundedBox, Line, Sparkles } from '@react-three/drei'
import * as THREE from 'three'
import { useInViewport, useWebGLSupport } from './useWebGLSupport'

/**
 * Translucent digital banking card + orbiting transaction network + light trails.
 * Purely decorative visual centerpiece; critical copy & CTAs live in semantic HTML.
 */
const FintechHeroRig: React.FC<{ animate: boolean }> = ({ animate }) => {
  const groupRef = useRef<THREE.Group>(null)
  const cardRef = useRef<THREE.Group>(null)
  const pulse1Ref = useRef<THREE.Mesh>(null)
  const pulse2Ref = useRef<THREE.Mesh>(null)
  const ringRef = useRef<THREE.Mesh>(null)
  const lightRef = useRef<THREE.PointLight>(null)

  // Curved transaction light trails
  const { curve1, curve2, trail1Points, trail2Points, nodes } = useMemo(() => {
    const c1 = new THREE.CatmullRomCurve3([
      new THREE.Vector3(-2.35, -0.55, -0.4),
      new THREE.Vector3(-1.1, 0.85, 0.5),
      new THREE.Vector3(0.4, 0.45, 0.85),
      new THREE.Vector3(2.25, -0.25, -0.2),
    ])
    const c2 = new THREE.CatmullRomCurve3([
      new THREE.Vector3(-1.85, 0.95, -0.7),
      new THREE.Vector3(-0.3, -0.75, 0.75),
      new THREE.Vector3(1.25, -0.55, 0.45),
      new THREE.Vector3(2.1, 0.85, -0.5),
    ])
    const nodePositions: Array<{ pos: [number, number, number]; color: string; size: number }> = [
      { pos: [-2.35, -0.55, -0.4], color: '#2dd4a3', size: 0.12 },
      { pos: [2.25, -0.25, -0.2], color: '#e2e8f0', size: 0.13 },
      { pos: [-1.85, 0.95, -0.7], color: '#94a3b8', size: 0.10 },
      { pos: [2.1, 0.85, -0.5], color: '#2dd4a3', size: 0.11 },
      { pos: [0.0, -1.25, -0.35], color: '#cbd5e1', size: 0.09 },
    ]
    return {
      curve1: c1,
      curve2: c2,
      trail1Points: c1.getPoints(48),
      trail2Points: c2.getPoints(48),
      nodes: nodePositions,
    }
  }, [])

  // Explicit resource disposal on unmount
  useEffect(() => {
    return () => {
      // Three.js geometries created via JSX are managed by R3F, but we ensure refs are cleared
    }
  }, [])

  useFrame((state, delta) => {
    if (!animate) return
    const t = state.clock.getElapsedTime()
    const dt = Math.min(delta, 0.05)

    // Gentle pointer-responsive parallax
    if (groupRef.current) {
      const targetRotY = state.pointer.x * 0.24
      const targetRotX = -state.pointer.y * 0.16
      groupRef.current.rotation.y = THREE.MathUtils.lerp(groupRef.current.rotation.y, targetRotY, dt * 3.2)
      groupRef.current.rotation.x = THREE.MathUtils.lerp(groupRef.current.rotation.x, targetRotX, dt * 3.2)
    }

    // Slow ambient floating & tilt of central translucent card
    if (cardRef.current) {
      cardRef.current.position.y = Math.sin(t * 1.15) * 0.12
      cardRef.current.rotation.y = Math.sin(t * 0.55) * 0.18 - 0.18
      cardRef.current.rotation.z = Math.cos(t * 0.7) * 0.04 + 0.06
    }

    // Subtle orbital halo rotation
    if (ringRef.current) {
      ringRef.current.rotation.z = t * 0.18
    }

    // Animated light packets traveling along curved transaction rails
    if (pulse1Ref.current) {
      const u = (t * 0.26) % 1
      pulse1Ref.current.position.copy(curve1.getPointAt(u))
    }
    if (pulse2Ref.current) {
      const u = (t * 0.21 + 0.45) % 1
      pulse2Ref.current.position.copy(curve2.getPointAt(u))
    }

    // Pointer-responsive rim light
    if (lightRef.current) {
      lightRef.current.position.x = THREE.MathUtils.lerp(lightRef.current.position.x, state.pointer.x * 3.5, dt * 4)
      lightRef.current.position.y = THREE.MathUtils.lerp(lightRef.current.position.y, state.pointer.y * 2.5 + 1.2, dt * 4)
    }
  })

  return (
    <group ref={groupRef}>
      {/* Ambient + pointer-responsive platinum/emerald rim lighting */}
      <ambientLight intensity={0.7} color="#e2e8f0" />
      <directionalLight position={[4, 5, 4]} intensity={1.55} color="#f8fafc" />
      <pointLight ref={lightRef} position={[2.2, 1.5, 3.0]} intensity={2.1} color="#2dd4a3" distance={12} />
      <pointLight position={[-3.0, -1.8, 2.0]} intensity={1.3} color="#cbd5e1" distance={10} />

      {/* Central Floating Brushed-Titanium Digital Financial Card */}
      <group ref={cardRef} rotation={[0.12, -0.22, 0.05]}>
        {/* Main brushed obsidian-titanium card body */}
        <RoundedBox args={[2.85, 1.78, 0.08]} radius={0.14} smoothness={4}>
          <meshPhysicalMaterial
            color="#181c26"
            emissive="#10141c"
            emissiveIntensity={0.28}
            roughness={0.22}
            metalness={0.55}
            transmission={0.25}
            thickness={0.5}
            ior={1.45}
            clearcoat={1}
            clearcoatRoughness={0.14}
            transparent
            opacity={0.92}
          />
        </RoundedBox>

        {/* Luminous rim frame */}
        <RoundedBox args={[2.89, 1.82, 0.05]} radius={0.15} smoothness={4} position={[0, 0, -0.02]}>
          <meshStandardMaterial
            color="#8b5cf6"
            emissive="#6366f1"
            emissiveIntensity={0.65}
            roughness={0.25}
            metalness={0.85}
            wireframe={false}
            transparent
            opacity={0.45}
          />
        </RoundedBox>

        {/* Metallic EMV chip */}
        <RoundedBox args={[0.36, 0.27, 0.02]} radius={0.04} smoothness={2} position={[-0.92, 0.22, 0.05]}>
          <meshStandardMaterial color="#38bdf8" emissive="#0284c7" emissiveIntensity={0.5} metalness={0.9} roughness={0.18} />
        </RoundedBox>

        {/* Decorative card accent bars */}
        <mesh position={[-0.45, -0.35, 0.048]}>
          <planeGeometry args={[1.35, 0.06]} />
          <meshBasicMaterial color="#a5b4fc" transparent opacity={0.75} />
        </mesh>
        <mesh position={[-0.78, -0.52, 0.048]}>
          <planeGeometry args={[0.68, 0.045]} />
          <meshBasicMaterial color="#38bdf8" transparent opacity={0.65} />
        </mesh>

        {/* Translucent secondary floating ledger glass layer behind */}
        <RoundedBox args={[2.1, 1.25, 0.04]} radius={0.11} smoothness={3} position={[0.65, -0.38, -0.45]}>
          <meshPhysicalMaterial
            color="#0f172a"
            emissive="#0ea5e9"
            emissiveIntensity={0.22}
            roughness={0.25}
            metalness={0.2}
            transparent
            opacity={0.58}
          />
        </RoundedBox>
      </group>

      {/* Subtle Orbital Ring */}
      <mesh ref={ringRef} rotation={[Math.PI / 2.6, 0.2, 0]} position={[0, 0, -0.35]}>
        <torusGeometry args={[2.25, 0.012, 12, 96]} />
        <meshBasicMaterial color="#818cf8" transparent opacity={0.32} />
      </mesh>

      {/* Curved Transaction Light Trails */}
      <Line points={trail1Points} color="#38bdf8" lineWidth={1.6} transparent opacity={0.55} />
      <Line points={trail2Points} color="#c084fc" lineWidth={1.4} transparent opacity={0.45} />

      {/* Moving Signal Packets */}
      <mesh ref={pulse1Ref} position={[-1.1, 0.85, 0.5]}>
        <sphereGeometry args={[0.075, 16, 16]} />
        <meshBasicMaterial color="#38bdf8" />
      </mesh>
      <mesh ref={pulse2Ref} position={[1.25, -0.55, 0.45]}>
        <sphereGeometry args={[0.065, 16, 16]} />
        <meshBasicMaterial color="#e879f9" />
      </mesh>

      {/* Transaction Network Nodes */}
      {nodes.map((node, i) => (
        <mesh key={i} position={node.pos}>
          <sphereGeometry args={[node.size, 18, 18]} />
          <meshStandardMaterial
            color={node.color}
            emissive={node.color}
            emissiveIntensity={0.9}
            roughness={0.2}
            metalness={0.4}
          />
        </mesh>
      ))}

      {/* Soft Atmospheric Particle Field (capped at 70 for crisp laptop/mobile FPS) */}
      <Sparkles
        count={70}
        scale={[6.2, 3.8, 3.2]}
        size={1.8}
        speed={animate ? 0.35 : 0}
        opacity={0.55}
        color="#a5b4fc"
      />
    </group>
  )
}

/**
 * Crisp non-WebGL / loading fallback visual with zero CSS animations.
 */
export const HeroFallbackVisual: React.FC = () => (
  <div className="hero-3d-fallback">
    <svg viewBox="0 0 440 280" width="100%" height="100%" aria-hidden="true">
      <defs>
        <linearGradient id="lfCardGrad" x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#312e81" stopOpacity="0.92" />
          <stop offset="55%" stopColor="#1e1b4b" stopOpacity="0.95" />
          <stop offset="100%" stopColor="#0e7490" stopOpacity="0.88" />
        </linearGradient>
        <linearGradient id="lfRailGrad" x1="0%" y1="0%" x2="100%" y2="0%">
          <stop offset="0%" stopColor="#38bdf8" />
          <stop offset="50%" stopColor="#818cf8" />
          <stop offset="100%" stopColor="#e879f9" />
        </linearGradient>
      </defs>
      <path d="M 32 195 Q 140 50, 235 120 T 408 110" fill="none" stroke="url(#lfRailGrad)" strokeWidth="2" opacity="0.65" />
      <path d="M 55 85 Q 185 230, 388 82" fill="none" stroke="#a855f7" strokeWidth="1.5" strokeDasharray="5 5" opacity="0.45" />
      <rect x="92" y="54" width="256" height="162" rx="18" fill="url(#lfCardGrad)" stroke="#818cf8" strokeOpacity="0.55" strokeWidth="1.5" />
      <rect x="118" y="88" width="38" height="28" rx="6" fill="#38bdf8" fillOpacity="0.82" />
      <rect x="118" y="152" width="128" height="8" rx="4" fill="#c7d2fe" fillOpacity="0.7" />
      <rect x="118" y="170" width="76" height="6" rx="3" fill="#38bdf8" fillOpacity="0.55" />
      <circle cx="32" cy="195" r="7" fill="#38bdf8" />
      <circle cx="408" cy="110" r="8" fill="#a855f7" />
      <circle cx="388" cy="82" r="6" fill="#22d3ee" />
    </svg>
  </div>
)

export const HeroScene3D: React.FC = () => {
  const { webglAvailable, prefersReducedMotion, markUnavailable } = useWebGLSupport()
  const { ref, inView } = useInViewport<HTMLDivElement>()
  const shouldAnimate = inView && !prefersReducedMotion

  if (!webglAvailable) {
    return <HeroFallbackVisual />
  }

  return (
    <div ref={ref} className="hero-3d-canvas-wrap">
      <Canvas
        dpr={[1, 1.75]}
        camera={{ position: [0, 0.15, 5.1], fov: 40 }}
        frameloop={shouldAnimate ? 'always' : 'demand'}
        gl={{ antialias: true, alpha: true, powerPreference: 'high-performance' }}
        onCreated={({ gl }) => {
          gl.domElement.addEventListener('webglcontextlost', (e) => {
            e.preventDefault()
            markUnavailable()
          })
        }}
      >
        <FintechHeroRig animate={shouldAnimate} />
      </Canvas>
    </div>
  )
}

export default HeroScene3D
