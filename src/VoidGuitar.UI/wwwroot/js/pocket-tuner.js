// 60 FPS GuitarTuna-style pitch indicator + scrolling vertical pitch history ribbon.
export function mountPocketTunerCanvas(canvas) {
    if (!canvas) return null;
    const ctx = canvas.getContext('2d');
    const state = {
        hasSignal: false,
        noteLetter: 'E',
        lockedLetter: '',
        cents: 0,
        displayCents: 0,
        hadSignal: false,
        tolerance: 3,
        opacity: 1,
        history: [],
        width: 375,
        height: 205,
        raf: 0,
        disposed: false
    };

    function resize() {
        const dpr = Math.min(window.devicePixelRatio || 1, 2);
        const rect = canvas.getBoundingClientRect();
        const w = Math.max(240, Math.round(rect.width || 375));
        const h = Math.max(150, Math.round(rect.height || 205));
        if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
            canvas.width = Math.round(w * dpr);
            canvas.height = Math.round(h * dpr);
        }
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        state.width = w;
        state.height = h;
    }

    function colorFor(c) {
        const a = Math.abs(c);
        if (a <= state.tolerance) return '#00d084';
        if (a <= 7) return '#f59e0b';
        return '#ff4d4f';
    }

    function draw() {
        if (state.disposed) return;
        const w = state.width;
        const h = state.height;
        const midX = w / 2;
        // Guarantee at least 68px margin from canvas edges at ±34 cents so the floating −35/+35 label never overlaps the 22px-radius bubble.
        const maxSideOffset = Math.max(40, Math.min(w * 0.42, midX - 68));
        const pxPerCent = maxSideOffset / 34;

        ctx.clearRect(0, 0, w, h);

        // Soft emerald tolerance zone around center axis
        const tolW = state.tolerance * pxPerCent;
        ctx.fillStyle = 'rgba(0, 208, 132, 0.08)';
        ctx.fillRect(midX - tolW, 0, tolW * 2, h);

        // Central vertical dashed target line (0 cents)
        ctx.save();
        ctx.strokeStyle = 'rgba(255, 255, 255, 0.40)';
        ctx.lineWidth = 1.6;
        ctx.setLineDash([6, 6]);
        ctx.beginPath();
        ctx.moveTo(midX, 0);
        ctx.lineTo(midX, h);
        ctx.stroke();
        ctx.restore();

        const headY = Math.round(h * 0.34);
        const trailStart = headY + 24;
        const trailLen = h - trailStart - 10;

        // Scrolling pitch history trail beneath the bubble
        const len = state.history.length;
        if (len > 1 && state.opacity > 0.02) {
            ctx.save();
            ctx.lineCap = 'round';
            ctx.lineJoin = 'round';
            const denom = Math.max(80, Math.min(128, len));
            for (let i = 0; i < len - 1; i++) {
                const c0 = Math.max(-36, Math.min(36, state.history[i]));
                const c1 = Math.max(-36, Math.min(36, state.history[i + 1]));
                const x0 = midX + c0 * pxPerCent;
                const x1 = midX + c1 * pxPerCent;
                const y0 = trailStart + (i / denom) * trailLen;
                const y1 = trailStart + ((i + 1) / denom) * trailLen;
                if (y0 > h) break;
                const midC = (c0 + c1) * 0.5;
                ctx.strokeStyle = colorFor(midC);
                ctx.globalAlpha = state.opacity * Math.max(0.08, 0.88 * (1 - i / denom));
                ctx.lineWidth = Math.abs(midC) <= state.tolerance ? 3.8 : 2.8;
                ctx.beginPath();
                ctx.moveTo(x0, y0);
                ctx.lineTo(x1, y1);
                ctx.stroke();
            }
            ctx.restore();
        }

        // Floating GuitarTuna bubble pin
        if (!state.hasSignal) {
            state.hadSignal = false;
            ctx.save();
            ctx.fillStyle = '#16181a';
            ctx.strokeStyle = state.lockedLetter ? '#00d084' : 'rgba(255, 255, 255, 0.82)';
            ctx.lineWidth = 2.6;
            ctx.beginPath();
            ctx.arc(midX, headY, 22, 0, Math.PI * 2);
            ctx.fill();
            ctx.stroke();
            ctx.fillStyle = state.lockedLetter ? '#00d084' : 'rgba(255, 255, 255, 0.82)';
            ctx.beginPath();
            ctx.moveTo(midX - 5, headY + 21);
            ctx.lineTo(midX + 5, headY + 21);
            ctx.lineTo(midX, headY + 28);
            ctx.closePath();
            ctx.fill();
            if (state.lockedLetter) {
                ctx.fillStyle = 'rgba(255, 255, 255, 0.72)';
                ctx.font = '800 16px system-ui, -apple-system, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText(state.lockedLetter, midX, headY + 1);
            }
            ctx.restore();
            return;
        }

        if (!state.hadSignal) {
            state.displayCents = state.cents;
            state.hadSignal = true;
        } else {
            state.displayCents += (state.cents - state.displayCents) * 0.24;
        }

        const clamped = Math.max(-34, Math.min(34, state.displayCents));
        const bx = midX + clamped * pxPerCent;
        const col = colorFor(state.displayCents);
        const inTune = Math.abs(state.displayCents) <= state.tolerance;

        ctx.save();
        ctx.globalAlpha = Math.max(0.15, state.opacity);

        // Guide line toward center 0 when out of tune
        if (!inTune) {
            ctx.save();
            ctx.strokeStyle = col;
            ctx.globalAlpha = state.opacity * 0.55;
            ctx.lineWidth = 2;
            ctx.beginPath();
            ctx.moveTo(bx + (clamped < 0 ? 25 : -25), headY);
            ctx.lineTo(midX + (clamped < 0 ? -4 : 4), headY);
            ctx.stroke();
            ctx.restore();
        } else {
            ctx.save();
            ctx.shadowColor = '#00d084';
            ctx.shadowBlur = 18;
            ctx.fillStyle = 'rgba(0, 208, 132, 0.20)';
            ctx.beginPath();
            ctx.arc(bx, headY, 27, 0, Math.PI * 2);
            ctx.fill();
            ctx.restore();
        }

        // Bubble circle
        ctx.fillStyle = '#16181a';
        ctx.strokeStyle = col;
        ctx.lineWidth = 3;
        ctx.beginPath();
        ctx.arc(bx, headY, 22, 0, Math.PI * 2);
        ctx.fill();
        ctx.stroke();

        // Downward pointer tip
        ctx.fillStyle = col;
        ctx.beginPath();
        ctx.moveTo(bx - 5, headY + 21);
        ctx.lineTo(bx + 5, headY + 21);
        ctx.lineTo(bx, headY + 28);
        ctx.closePath();
        ctx.fill();

        // Note letter inside bubble
        ctx.fillStyle = '#ffffff';
        ctx.font = '800 17px system-ui, -apple-system, sans-serif';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.fillText(state.noteLetter, bx, headY + 1);

        // Floating directional deviation readout (-8 on left, +4 on right)
        const cInt = Math.round(state.cents);
        if (!inTune) {
            const label = cInt < 0 ? `\u2212${Math.abs(cInt)}` : `+${cInt}`;
            const lx = cInt < 0 ? bx - 42 : bx + 42;
            ctx.fillStyle = col;
            ctx.font = '800 18px ui-monospace, SFMono-Regular, monospace';
            ctx.textAlign = 'center';
            ctx.fillText(label, lx, headY + 1);
        }

        ctx.restore();
    }

    const observer = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(() => {
        resize();
        draw();
    }) : null;
    observer?.observe(canvas);
    resize();
    draw();

    return {
        update(snapshot) {
            if (state.disposed) return;
            state.hasSignal = Boolean(snapshot.hasSignal);
            state.noteLetter = snapshot.noteLetter || 'E';
            state.lockedLetter = snapshot.lockedLetter || '';
            state.cents = Number(snapshot.cents) || 0;
            state.tolerance = Number(snapshot.tolerance) || 3;
            state.opacity = snapshot.opacity !== undefined ? Number(snapshot.opacity) : 1;
            state.history = Array.isArray(snapshot.history) ? snapshot.history : [];
            if (!state.raf) {
                state.raf = requestAnimationFrame(() => {
                    state.raf = 0;
                    draw();
                });
            }
        },
        dispose() {
            state.disposed = true;
            if (state.raf) cancelAnimationFrame(state.raf);
            observer?.disconnect();
        }
    };
}
