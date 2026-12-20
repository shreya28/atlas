import { useReducedMotion } from 'motion/react'
import * as m from 'motion/react-m'
import { editorialTransition } from '@/design/motion'

/**
 * Hero artwork: an orthographic graticule with one journey drawn across it.
 * Pure SVG, no external imagery. The route draws itself once on load; that is
 * the page's single orchestrated motion moment.
 */
const R = 210
const C = 240

function meridian(offset: number) {
  // An ellipse of decreasing width approximates a meridian seen from the front.
  const rx = Math.abs(Math.cos(offset)) * R
  return `M ${C} ${C - R} A ${rx} ${R} 0 0 ${offset > 0 ? 1 : 0} ${C} ${C + R}`
}

function parallel(lat: number) {
  const y = C - Math.sin(lat) * R
  const rx = Math.cos(lat) * R
  return `M ${C - rx} ${y} A ${rx} ${rx * 0.18} 0 0 0 ${C + rx} ${y}`
}

const meridians = [-1.25, -0.85, -0.42, 0.42, 0.85, 1.25]
const parallels = [-0.9, -0.5, 0, 0.5, 0.9]

const stops = [
  { x: 152, y: 182 },
  { x: 236, y: 262 },
  { x: 338, y: 214 },
]

export function RouteGlobe() {
  const reduce = useReducedMotion()
  const draw = reduce ? { pathLength: 1 } : { pathLength: [0, 1] }

  return (
    <svg viewBox="0 0 480 480" role="img" aria-label="A globe with a journey drawn between three places" className="h-auto w-full">
      <circle cx={C} cy={C} r={R} className="fill-raised stroke-line-strong" strokeWidth="1.2" />
      <g className="stroke-line-strong" fill="none" strokeWidth="0.9">
        <line x1={C} y1={C - R} x2={C} y2={C + R} />
        {meridians.map((offset) => (
          <path key={offset} d={meridian(offset)} />
        ))}
        {parallels.map((p) => (
          <path key={p} d={parallel(p)} />
        ))}
      </g>

      <m.path
        d={`M ${stops[0].x} ${stops[0].y} Q 180 262 ${stops[1].x} ${stops[1].y} T ${stops[2].x} ${stops[2].y}`}
        fill="none"
        className="stroke-terracotta"
        strokeWidth="2.2"
        strokeLinecap="round"
        initial={{ pathLength: reduce ? 1 : 0 }}
        animate={draw}
        transition={{ ...editorialTransition, duration: 1.6, delay: 0.3 }}
      />

      {stops.map((s, i) => (
        <m.g
          key={i}
          initial={{ opacity: reduce ? 1 : 0, scale: reduce ? 1 : 0.6 }}
          animate={{ opacity: 1, scale: 1 }}
          transition={{ ...editorialTransition, delay: reduce ? 0 : 0.3 + i * 0.6 }}
          style={{ transformOrigin: `${s.x}px ${s.y}px` }}
        >
          <circle cx={s.x} cy={s.y} r="9" className="fill-paper stroke-forest" strokeWidth="1.6" />
          <circle cx={s.x} cy={s.y} r="3.2" className={i === stops.length - 1 ? 'fill-terracotta' : 'fill-forest'} />
        </m.g>
      ))}
    </svg>
  )
}
