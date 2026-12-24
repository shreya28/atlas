import { apiUp } from './accounts'
import { expect, isMobile, test } from './fixtures'
import { mapReady, stubBaseMap } from './maps'

// Recording a trace takes snapshots all the time, which halves the frame rate this test is about.
test.use({ trace: 'off' })

test('panning keeps a usable frame rate', async ({ page, request }, info) => {
  test.skip(isMobile(page.viewportSize()?.width), 'Measured with a mouse drag on the larger viewports.')
  test.skip(!(await apiUp(request)), 'The API is not running.')
  await stubBaseMap(page)
  await page.goto('/map')
  await mapReady(page)
  const box = (await page.locator('.maplibregl-canvas').boundingBox())!
  const cx = box.x + box.width / 2
  const cy = box.y + box.height / 2
  await page.evaluate(() => {
    const w = window as unknown as { __frames: number[]; __counting: boolean }
    w.__frames = []
    w.__counting = true
    const tick = (t: number) => {
      w.__frames.push(t)
      if (w.__counting) requestAnimationFrame(tick)
    }
    requestAnimationFrame(tick)
  })
  await page.mouse.move(cx, cy)
  await page.mouse.down()
  for (let i = 1; i <= 60; i++) await page.mouse.move(cx - i * 6, cy + Math.sin(i / 6) * 40)
  await page.mouse.up()
  const frames = await page.evaluate(() => {
    const w = window as unknown as { __frames: number[]; __counting: boolean }
    w.__counting = false
    return w.__frames
  })
  const seconds = (frames.at(-1)! - frames[0]) / 1000
  const fps = (frames.length - 1) / seconds
  const gaps = frames.slice(1).map((t, i) => t - frames[i])
  const worst = Math.max(...gaps)
  info.annotations.push({ type: 'frame rate', description: `${fps.toFixed(1)} fps over ${seconds.toFixed(2)} s, longest frame ${worst.toFixed(0)} ms` })
  expect(fps, 'average frames per second while panning').toBeGreaterThan(30)
  expect(worst, 'longest single frame (ms) while panning').toBeLessThan(250)
})
