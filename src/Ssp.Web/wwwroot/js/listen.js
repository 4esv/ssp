// The first paint and the Blazor page share one player. Only a visitor's action loads audio.
const clips = new Map()
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')
let panel, context, source, started, frame, clip, dry, trace
let sound = 'overdrive', guitar = false, loop = false, msPerDivision = 1
let offset = 0, request = 0, playing = false

async function decode(name) {
    const response = await fetch(`demo/${name}.mp3`)
    if (!response.ok) throw new Error(name)
    const buffer = await context.decodeAudioData(await response.arrayBuffer())
    // Playback can detach a channel view. Keep a copy for the two canvases.
    const samples = buffer.getChannelData(0).slice()
    let peak = 0
    for (const sample of samples) peak = Math.max(peak, Math.abs(sample))
    return { buffer, samples, peak }
}

function load(name) {
    if (!clips.has(name)) {
        clips.set(name, decode(name).catch(error => {
            clips.delete(name)
            throw error
        }))
    }
    return clips.get(name)
}

function position() {
    // Elapsed time includes earlier passes even after the visitor turns Loop off.
    return source ? (context.currentTime - started) % clip.buffer.duration : offset
}

function stop() {
    if (!source) return
    offset = position()
    source.onended = null
    source.stop()
    source.disconnect()
    source = null
    cancelAnimationFrame(frame)
}

function start() {
    if (offset >= clip.buffer.duration) offset = 0
    source = context.createBufferSource()
    source.buffer = clip.buffer
    source.loop = loop
    source.connect(context.destination)
    source.onended = () => {
        stop()
        playing = false
        offset = 0
        draw()
    }
    started = context.currentTime - offset
    source.start(0, offset)
    frame = requestAnimationFrame(tick)
}

async function update() {
    // A different sound or a navigation can overtake a download.
    const id = ++request
    draw()
    if (!playing && !guitar) return
    try {
        context ??= new AudioContext()
        const [selected, input] = await Promise.all([
            load(sound),
            guitar ? load('dry') : dry,
            playing && context.resume(),
        ])
        if (id !== request) return
        clip = selected
        dry = input
        draw()
        if (playing && !source) start()
    } catch {
        if (id !== request) return
        playing = !!source
        guitar = false
        draw()
        panel.querySelector('.wave-status').textContent = 'Cannot load the audio. Press a sound to try again.'
    }
}

function draw() {
    for (const button of panel.querySelectorAll('[data-sound]')) {
        const on = button.dataset.sound === sound
        button.classList.toggle('on', on)
        button.setAttribute('aria-pressed', String(on && playing))
    }
    for (const about of panel.querySelectorAll('[data-about]')) about.hidden = about.dataset.about !== sound
    for (const button of panel.querySelectorAll('[data-view]')) {
        button.setAttribute('aria-pressed', String(button.dataset.view === (guitar ? 'guitar' : 'note')))
    }
    const wave = panel.querySelector('img.wave')
    const src = `demo/${sound}.svg`
    if (wave.getAttribute('src') !== src) wave.setAttribute('src', src)
    wave.hidden = guitar
    panel.querySelector('.guitar-wave').hidden = !guitar
    panel.querySelector('[data-loop]').checked = loop
    panel.querySelector('select').value = String(msPerDivision)
    const loading = guitar && (!dry || !clip)
    panel.querySelector('.wave-status').textContent = loading ? 'Loading the wave…' : ''
    const slider = panel.querySelector('input[type=range]')
    slider.disabled = loading
    if (!guitar) return
    panel.querySelector('[data-wet]').hidden = sound === 'dry'
    const name = panel.querySelector('[data-sound].on').textContent
    panel.querySelector('.trace').setAttribute('aria-label', sound === 'dry'
        ? 'Dry guitar.' : `Dashed line: dry guitar. Solid line: ${name} through the cabinet.`)
    if (clip) slider.max = Math.round(clip.buffer.duration * 1000)
    resize()
}

function surface(canvas) {
    const w = canvas.clientWidth, h = canvas.clientHeight
    const ratio = devicePixelRatio || 1
    canvas.width = Math.round(w * ratio)
    canvas.height = Math.round(h * ratio)
    const ctx = canvas.getContext('2d')
    ctx.scale(ratio, ratio)
    return { ctx, w, h }
}

function resize() {
    if (!panel || !guitar) return
    trace = surface(panel.querySelector('.trace'))
    const { ctx, w, h } = surface(panel.querySelector('.playhead canvas'))
    if (!clip || !dry) return
    const style = getComputedStyle(panel)
    trace.ink = style.getPropertyValue('--ink').trim()
    trace.dim = style.getPropertyValue('--dim').trim()
    // Keep the high and low peaks in each pixel of the full clip.
    const stride = clip.samples.length / w
    const scale = h * 0.48 / (clip.peak || 1)
    ctx.fillStyle = trace.ink
    for (let x = 0; x < w; x++) {
        let high = 0, low = 0
        for (let i = Math.floor(x * stride); i < Math.floor((x + 1) * stride); i++) {
            high = Math.max(high, clip.samples[i])
            low = Math.min(low, clip.samples[i])
        }
        ctx.fillRect(x, h / 2 - high * scale, 1, Math.max(1, (high - low) * scale))
    }
    showPosition()
}

function showPosition(animate = false) {
    const time = position()
    const slider = panel.querySelector('input[type=range]')
    slider.value = Math.round(time * 1000)
    slider.setAttribute('aria-valuetext', time.toFixed(3) + ' seconds')
    panel.querySelector('[data-time]').firstChild.nodeValue = time.toFixed(3) + ' s'
    if (animate && reducedMotion.matches) return

    const { ctx, w, h } = trace
    ctx.clearRect(0, 0, w, h)
    const count = Math.round(10 * msPerDivision * clip.buffer.sampleRate / 1000)
    const first = Math.round(time * clip.buffer.sampleRate)
    // Use a single scale for both recordings and keep it fixed as the clip plays.
    const scale = h * 0.46 / (Math.max(clip.peak, dry.peak) || 1)
    function line(samples, reference) {
        ctx.beginPath()
        ctx.setLineDash(reference ? [5, 4] : [])
        ctx.strokeStyle = reference ? trace.dim : trace.ink
        ctx.lineWidth = reference ? 1.5 : 2
        ctx.lineJoin = 'round'
        for (let i = 0; i < count && first + i < samples.length; i++) {
            ctx.lineTo(i * w / (count - 1), h / 2 - samples[first + i] * scale)
        }
        ctx.stroke()
    }
    if (clip !== dry) line(dry.samples, true)
    line(clip.samples, false)
}

function tick() {
    if (guitar && dry) showPosition(true)
    frame = requestAnimationFrame(tick)
}

document.addEventListener('click', event => {
    const button = event.target.closest?.('.hear button')
    if (!panel || !button) return
    if (button.dataset.view) {
        guitar = button.dataset.view === 'guitar'
    } else if (button.dataset.sound) {
        stop()
        if (button.dataset.sound !== sound) {
            sound = button.dataset.sound
            clip = null
            offset = 0
            playing = true
        } else playing = !playing
    }
    update()
})

document.addEventListener('input', event => {
    if (!panel || !panel.contains(event.target)) return
    const control = event.target
    if (control.matches('[data-loop]')) {
        loop = control.checked
        if (source) source.loop = loop
    } else if (control.matches('select')) {
        msPerDivision = Number(control.value)
        if (clip && dry) showPosition()
    } else if (control.matches('input[type=range]')) {
        stop()
        offset = control.valueAsNumber / 1000
        if (playing) start()
        showPosition()
    }
})

const size = new ResizeObserver(resize)
function mount() {
    const next = document.querySelector('main.app .hear, html:not(.opening) .hear')
    if (next === panel) return
    size.disconnect()
    panel = next
    if (!panel) {
        ++request
        stop()
        playing = false
        guitar = false
        offset = 0
        return
    }
    size.observe(panel.querySelector('.trace'))
    draw()
}
matchMedia('(prefers-color-scheme: dark)').addEventListener('change', resize)
new MutationObserver(mount).observe(document.getElementById('app'), { childList: true, subtree: true })
mount()
