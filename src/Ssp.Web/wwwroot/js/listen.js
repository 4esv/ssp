// The landing page's five sounds. A press plays one and shows its wave, and a second press stops it.
// The page is there before Blazor, which then replaces it with the same markup, so the clicks are caught on the
// document and the state is drawn again on the new markup.
const player = new Audio()
let sound = 'overdrive'

function draw() {
    const hear = document.querySelector('.hear')
    if (!hear) {
        player.pause()
        return
    }
    const playing = !player.paused
    for (const button of hear.querySelectorAll('[data-sound]')) {
        const on = button.dataset.sound === sound
        button.classList.toggle('on', on)
        button.setAttribute('aria-pressed', String(on && playing))
    }
    for (const about of hear.querySelectorAll('[data-about]')) about.hidden = about.dataset.about !== sound
    const wave = hear.querySelector('.wave')
    const src = `demo/${sound}.svg`
    if (wave.getAttribute('src') !== src) wave.setAttribute('src', src)
}

document.addEventListener('click', (event) => {
    const button = event.target.closest?.('.hear [data-sound]')
    if (!button) return
    if (button.dataset.sound === sound && !player.paused) {
        player.pause()
        return
    }
    sound = button.dataset.sound
    player.src = `demo/${sound}.mp3`
    player.play().catch(() => {}) // NOTE: A browser can refuse to play. The wave and the words still change.
    draw()
})
for (const change of ['play', 'pause', 'ended']) player.addEventListener(change, draw)

const app = document.getElementById('app')
new MutationObserver(draw).observe(app, { childList: true, subtree: true })
draw()
