import random, math

R = random.Random(11)

DEFS = '''<defs>
<filter id="sh" x="-30%" y="-30%" width="170%" height="170%"><feDropShadow dx="3" dy="4" stdDeviation="2" flood-color="#000" flood-opacity=".5"/></filter>
<filter id="sh2" x="-30%" y="-30%" width="170%" height="170%"><feDropShadow dx="1.5" dy="2" stdDeviation="1" flood-color="#000" flood-opacity=".55"/></filter>
<filter id="rough" x="-15%" y="-15%" width="130%" height="130%"><feTurbulence type="fractalNoise" baseFrequency=".03" numOctaves="3" seed="4" result="n"/><feDisplacementMap in="SourceGraphic" in2="n" scale="26"/></filter>
<filter id="grain" x="0" y="0" width="100%" height="100%"><feTurbulence type="fractalNoise" baseFrequency=".85" numOctaves="2" seed="5"/><feColorMatrix values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  .9 0 0 0 -.25"/></filter>
<filter id="blur4"><feGaussianBlur stdDeviation="4"/></filter>
<filter id="blur8" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="8"/></filter>
<linearGradient id="gm" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#a7aeb5"/><stop offset="1" stop-color="#686e75"/></linearGradient>
<linearGradient id="gmd" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#737a81"/><stop offset="1" stop-color="#454a50"/></linearGradient>
<linearGradient id="gy" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f0bd3c"/><stop offset="1" stop-color="#b8821a"/></linearGradient>
<linearGradient id="gbl" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#4f86b5"/><stop offset="1" stop-color="#2e5779"/></linearGradient>
<linearGradient id="gwood" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#b98a55"/><stop offset="1" stop-color="#8a6236"/></linearGradient>
<radialGradient id="tank" cx=".38" cy=".35" r=".8"><stop offset="0" stop-color="#e6eaee"/><stop offset=".55" stop-color="#9aa2aa"/><stop offset="1" stop-color="#555b62"/></radialGradient>
<radialGradient id="glowO"><stop offset="0" stop-color="#ffb347" stop-opacity=".9"/><stop offset="1" stop-color="#ffb347" stop-opacity="0"/></radialGradient>
<radialGradient id="glowR"><stop offset="0" stop-color="#ff3b3b" stop-opacity=".9"/><stop offset="1" stop-color="#ff3b3b" stop-opacity="0"/></radialGradient>
<radialGradient id="glowB"><stop offset="0" stop-color="#4a8dff" stop-opacity=".9"/><stop offset="1" stop-color="#4a8dff" stop-opacity="0"/></radialGradient>
<radialGradient id="glowG"><stop offset="0" stop-color="#7dff9b" stop-opacity=".8"/><stop offset="1" stop-color="#7dff9b" stop-opacity="0"/></radialGradient>
<pattern id="beltH" width="16" height="32" patternUnits="userSpaceOnUse"><rect width="16" height="32" fill="#474a50"/><rect width="16" height="4" fill="#26282b"/><rect y="28" width="16" height="4" fill="#26282b"/><rect y="4" width="16" height="1" fill="#6d7178"/><rect y="27" width="16" height="1" fill="#33363a"/><path d="M4 9L11 16L4 23" fill="none" stroke="#e5a823" stroke-width="3" stroke-linecap="square"/><animateTransform attributeName="patternTransform" type="translate" from="0 0" to="16 0" dur=".7s" repeatCount="indefinite"/></pattern>
<pattern id="beltV" width="32" height="16" patternUnits="userSpaceOnUse"><rect width="32" height="16" fill="#474a50"/><rect width="4" height="16" fill="#26282b"/><rect x="28" width="4" height="16" fill="#26282b"/><rect x="4" width="1" height="16" fill="#6d7178"/><rect x="27" width="1" height="16" fill="#33363a"/><path d="M9 4L16 11L23 4" fill="none" stroke="#e5a823" stroke-width="3" stroke-linecap="square"/><animateTransform attributeName="patternTransform" type="translate" from="0 0" to="0 16" dur=".7s" repeatCount="indefinite"/></pattern>
<pattern id="hazard" width="16" height="16" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><rect width="16" height="16" fill="#e3b02a"/><rect width="8" height="16" fill="#26272a"/></pattern>
<pattern id="stone" width="24" height="12" patternUnits="userSpaceOnUse"><rect width="24" height="12" fill="#7b7d80"/><path d="M0 .5H24M0 6.5H24M0 .5V6.5M12 6.5V12" stroke="#4d4f52" stroke-width="1" fill="none"/><rect x="1" y="1" width="10" height="5" fill="#8a8c8f" opacity=".5"/><rect x="13" y="7" width="10" height="4" fill="#6a6c6f" opacity=".5"/></pattern>
<pattern id="wood" width="64" height="32" patternUnits="userSpaceOnUse"><rect width="64" height="32" fill="#a07a4c"/><rect y="0" width="64" height="8" fill="#a67f50"/><rect y="8" width="64" height="8" fill="#98724518"/><rect y="8" width="64" height="8" fill="#9a7447"/><rect y="16" width="64" height="8" fill="#a98352"/><rect y="24" width="64" height="8" fill="#966f43"/><path d="M0 8H64M0 16H64M0 24H64M0 0H64M22 0V8M50 8V16M12 16V24M40 24V32" stroke="#5e4226" stroke-width="1" opacity=".7" fill="none"/></pattern>
<pattern id="steel" width="32" height="32" patternUnits="userSpaceOnUse"><rect width="32" height="32" fill="#8a9097"/><rect x=".5" y=".5" width="31" height="31" fill="none" stroke="#6a7077" stroke-width="1"/><rect x="2" y="2" width="12" height="1" fill="#a6acb2"/><circle cx="4" cy="4" r="1" fill="#5d636a"/><circle cx="28" cy="28" r="1" fill="#5d636a"/></pattern>
<pattern id="conc" width="32" height="32" patternUnits="userSpaceOnUse"><rect width="32" height="32" fill="#92948f"/><rect x=".5" y=".5" width="31" height="31" fill="none" stroke="#7d7f7a" stroke-width="1"/></pattern>
<pattern id="asph" width="64" height="64" patternUnits="userSpaceOnUse"><rect width="64" height="64" fill="#45484c"/></pattern>
<pattern id="tilled" width="32" height="16" patternUnits="userSpaceOnUse"><rect width="32" height="16" fill="#5b4126"/><rect y="0" width="32" height="5" fill="#6d4e2f"/><rect y="11" width="32" height="5" fill="#4a3320"/></pattern>
<pattern id="chain" width="8" height="8" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><path d="M0 0H8M0 0V8" stroke="#2b2d30" stroke-width=".8" opacity=".55"/></pattern>
</defs>'''


def grass(x, y, w, h, n=None, base='#5f7f3b'):
    n = n or int(w * h / 420)
    s = [f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{base}"/>']
    s.append('<g filter="url(#rough)" opacity=".55">')
    for _ in range(max(3, int(w * h / 26000))):
        cx = x + R.random() * w; cy = y + R.random() * h
        s.append(f'<ellipse cx="{cx:.0f}" cy="{cy:.0f}" rx="{R.randint(30,80)}" ry="{R.randint(20,50)}" fill="{R.choice(["#6d8e44","#547334","#6a8a3d"])}"/>')
    for _ in range(max(2, int(w * h / 60000))):
        cx = x + R.random() * w; cy = y + R.random() * h
        s.append(f'<ellipse cx="{cx:.0f}" cy="{cy:.0f}" rx="{R.randint(22,50)}" ry="{R.randint(14,30)}" fill="#7a6140" opacity=".8"/>')
    s.append('</g>')
    cols = ['#78994a', '#4d6b2e', '#86a655', '#43602a']
    s.append('<g stroke-linecap="round" stroke-width="1.3" fill="none">')
    for _ in range(n):
        px = x + R.random() * w; py = y + R.random() * h
        c = R.choice(cols)
        s.append(f'<path d="M{px:.0f} {py:.0f}l{R.randint(-2,2)} {-R.randint(3,6)}M{px+2:.0f} {py:.0f}l{R.randint(-2,3)} {-R.randint(2,5)}" stroke="{c}" opacity=".7"/>')
    s.append('</g>')
    return ''.join(s)


def dirt(x, y, w, h, base='#8a6c47'):
    s = [f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{base}"/>']
    s.append('<g filter="url(#rough)" opacity=".5">')
    for _ in range(max(3, int(w * h / 22000))):
        cx = x + R.random() * w; cy = y + R.random() * h
        s.append(f'<ellipse cx="{cx:.0f}" cy="{cy:.0f}" rx="{R.randint(18,50)}" ry="{R.randint(10,30)}" fill="{R.choice(["#7c5f3d","#98794f","#6f5536"])}"/>')
    s.append('</g>')
    for _ in range(int(w * h / 300)):
        px = x + R.random() * w; py = y + R.random() * h
        s.append(f'<circle cx="{px:.0f}" cy="{py:.0f}" r="{R.choice([.8,1,1.4])}" fill="{R.choice(["#5d452b","#b19370","#4f3b25"])}" opacity=".7"/>')
    return ''.join(s)


def concrete(x, y, w, h, stains=3):
    s = [f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="url(#conc)"/>']
    s.append('<g filter="url(#rough)">')
    for _ in range(stains):
        cx = x + R.random() * w; cy = y + R.random() * h
        s.append(f'<ellipse cx="{cx:.0f}" cy="{cy:.0f}" rx="{R.randint(14,40)}" ry="{R.randint(8,22)}" fill="#2f302d" opacity=".16"/>')
    s.append('</g>')
    for _ in range(max(1, stains)):
        px = x + R.random() * (w - 40); py = y + R.random() * (h - 40)
        pts = [(px, py)]
        for _k in range(4):
            pts.append((pts[-1][0] + R.randint(4, 14), pts[-1][1] + R.randint(-8, 10)))
        s.append('<polyline points="' + ' '.join(f'{a:.0f},{b:.0f}' for a, b in pts) + '" fill="none" stroke="#5f615d" stroke-width="1" opacity=".7"/>')
    return ''.join(s)


def rivets(x, y, w, h, m=5):
    o = ''
    for (a, b) in [(x + m, y + m), (x + w - m, y + m), (x + m, y + h - m), (x + w - m, y + h - m)]:
        o += f'<circle cx="{a}" cy="{b}" r="1.6" fill="#3f4348"/><circle cx="{a-.5}" cy="{b-.5}" r=".7" fill="#c7cdd3"/>'
    return o


def base(x, y, w, h, grad='gm'):
    return (f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="4" fill="#1e2023" filter="url(#sh)"/>'
            f'<rect x="{x+2}" y="{y+2}" width="{w-4}" height="{h-4}" rx="3" fill="url(#{grad})"/>'
            f'<path d="M{x+4} {y+3}H{x+w-4}" stroke="#fff" stroke-opacity=".4" stroke-width="1"/>' + rivets(x, y, w, h))


def dryer(x, y):
    o = base(x, y, 96, 96)
    o += f'<rect x="{x+10}" y="{y+10}" width="76" height="62" rx="2" fill="#2b2d30"/>'
    for i in range(7):
        yy = y + 13 + i * 8.5
        o += f'<rect x="{x+13}" y="{yy:.1f}" width="70" height="5" fill="#5d4a35"/><rect x="{x+13}" y="{yy+4:.1f}" width="70" height="1.4" fill="#ffb347" opacity=".85"/>'
    o += f'<rect x="{x+10}" y="{y+10}" width="76" height="62" rx="2" fill="url(#glowO)" opacity=".35"/>'
    o += f'<rect x="{x+10}" y="{y+76}" width="40" height="12" rx="2" fill="#40454b"/>'
    for i in range(5):
        o += f'<rect x="{x+13+i*7}" y="{y+78}" width="4" height="8" fill="#1d1f22"/>'
    o += f'<circle cx="{x+72}" cy="{y+82}" r="5" fill="#1d1f22"/><circle cx="{x+72}" cy="{y+82}" r="3.2" fill="#6ff08f"/><circle cx="{x+72}" cy="{y+82}" r="9" fill="url(#glowG)"/>'
    o += f'<path d="M{x+4} {y+48}l-3 0M{x+92} {y+48}l3 0" stroke="#e5a823" stroke-width="3"/>'
    return o


def cooker(x, y):
    o = base(x, y, 96, 96, 'gmd')
    cx, cy = x + 48, y + 50
    o += f'<circle cx="{cx+3}" cy="{cy+4}" r="34" fill="#000" opacity=".35"/><circle cx="{cx}" cy="{cy}" r="34" fill="url(#tank)" stroke="#2a2d31" stroke-width="2"/>'
    o += f'<circle cx="{cx}" cy="{cy}" r="27" fill="none" stroke="#fff" stroke-opacity=".25" stroke-width="1"/>'
    o += f'<circle cx="{cx}" cy="{cy}" r="13" fill="#3b4046" stroke="#1d1f22" stroke-width="2"/><circle cx="{cx}" cy="{cy}" r="9" fill="#8a949c"/>'
    o += f'<path d="M{cx-9} {cy}H{cx+9}M{cx} {cy-9}V{cy+9}" stroke="#2d3136" stroke-width="2.5"/>'
    for a in range(0, 360, 45):
        r = math.radians(a)
        o += f'<circle cx="{cx+math.cos(r)*30:.1f}" cy="{cy+math.sin(r)*30:.1f}" r="2" fill="#3a3e43"/>'
    o += f'<circle cx="{x+16}" cy="{y+16}" r="7" fill="#e9e5d6" stroke="#222" stroke-width="1.5"/><path d="M{x+16} {y+16}l4 -3" stroke="#c0392b" stroke-width="1.6"/>'
    o += f'<circle cx="{x+80}" cy="{y+14}" r="9" fill="url(#glowO)"/><circle cx="{x+80}" cy="{y+14}" r="3" fill="#ffb347"/>'
    o += f'<circle cx="{cx+10}" cy="{cy-26}" r="8" fill="#fff" opacity=".22"/><circle cx="{cx+16}" cy="{cy-34}" r="6" fill="#fff" opacity=".16"/>'
    return o


def packager(x, y):
    o = base(x, y, 96, 96)
    o += f'<rect x="{x+8}" y="{y+34}" width="80" height="28" fill="url(#beltH)"/><rect x="{x+8}" y="{y+34}" width="80" height="28" fill="none" stroke="#1d1f22" stroke-width="1.5"/>'
    for i, bx in enumerate((14, 42, 68)):
        o += f'<rect x="{x+bx}" y="{y+39}" width="16" height="18" rx="1.5" fill="#b78a56" stroke="#5a3f21" stroke-width="1"/><path d="M{x+bx+8} {y+39}V{y+57}" stroke="#e8e0cf" stroke-width="2"/>'
    o += f'<rect x="{x+34}" y="{y+8}" width="28" height="22" rx="2" fill="#40454b" stroke="#1d1f22" stroke-width="1.5"/><rect x="{x+40}" y="{y+22}" width="16" height="14" fill="#2a2d31"/><path d="M{x+36} {y+12}H{x+60}" stroke="#e5a823" stroke-width="2"/>'
    o += f'<rect x="{x+8}" y="{y+68}" width="38" height="20" rx="2" fill="#2b3a2f"/><text x="{x+27}" y="{y+82}" font-family="monospace" font-size="9" text-anchor="middle" fill="#7dff9b">042</text>'
    o += f'<circle cx="{x+76}" cy="{y+78}" r="6" fill="#26282b"/><circle cx="{x+76}" cy="{y+78}" r="3" fill="#e5a823"/>'
    return o


def sprinkler(x, y, spray=True):
    o = ''
    if spray:
        o += f'<circle cx="{x}" cy="{y}" r="24" fill="#8fd0f2" opacity=".18"/><circle cx="{x}" cy="{y}" r="16" fill="#8fd0f2" opacity=".18"/>'
    o += f'<circle cx="{x}" cy="{y}" r="5" fill="#2b2d30"/><circle cx="{x}" cy="{y}" r="3.5" fill="#4aa3d9"/><path d="M{x-6} {y}H{x+6}M{x} {y-6}V{y+6}" stroke="#d9e8f2" stroke-width="1.2"/>'
    return o


def pipe(pts, w=8):
    d = 'M' + ' L'.join(f'{a} {b}' for a, b in pts)
    return (f'<path d="{d}" fill="none" stroke="#14202a" stroke-width="{w+3}" stroke-linejoin="round" stroke-linecap="round" transform="translate(2 3)" opacity=".35"/>'
            f'<path d="{d}" fill="none" stroke="#1b3a52" stroke-width="{w+2}" stroke-linejoin="round" stroke-linecap="round"/>'
            f'<path d="{d}" fill="none" stroke="#3f9ad1" stroke-width="{w-1}" stroke-linejoin="round" stroke-linecap="round"/>'
            f'<path d="{d}" fill="none" stroke="#9bd6f5" stroke-width="1.6" stroke-linejoin="round" stroke-linecap="round" transform="translate(-1.5 -1.5)" opacity=".8"/>')


def leaf_plant(cx, cy, stage, sc=1.0):
    n = [3, 5, 7, 9][stage]
    L = [5, 7.5, 9.5, 11][stage]
    o = f'<g transform="translate({cx} {cy}) scale({sc})"><ellipse cx="2" cy="3" rx="{L}" ry="{L*0.7:.1f}" fill="#000" opacity=".28"/>'
    for i in range(n):
        a = i * 360 / n + (stage * 13)
        col = ['#6aa63a', '#4f8f2c', '#7dbb45'][i % 3]
        o += f'<ellipse cx="{L*0.62:.1f}" cy="0" rx="{L*0.62:.1f}" ry="{L*0.26:.1f}" transform="rotate({a:.0f})" fill="{col}" stroke="#2f5a1a" stroke-width=".7"/>'
        if stage >= 2:
            o += f'<path d="M{L*0.15:.1f} 0H{L*1.1:.1f}" transform="rotate({a:.0f})" stroke="#2f5a1a" stroke-width=".5" opacity=".7"/>'
    o += '<circle r="2.2" fill="#3d7a22"/>'
    if stage == 3:
        for (bx, by) in [(-2, -1), (2, 1.5), (0, 3), (-1.5, 2.5), (1.5, -2)]:
            o += f'<circle cx="{bx}" cy="{by}" r="1.7" fill="#e9f28c" stroke="#9aa83a" stroke-width=".5"/>'
    o += '</g>'
    return o


def planter(x, y, w=96, h=36, stages=(3, 2, 1)):
    o = (f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="3" fill="#2a2018" filter="url(#sh2)"/>'
         f'<rect x="{x+2}" y="{y+2}" width="{w-4}" height="{h-4}" rx="2" fill="url(#gwood)"/>'
         f'<rect x="{x+5}" y="{y+5}" width="{w-10}" height="{h-10}" rx="2" fill="#4b3622"/><rect x="{x+5}" y="{y+5}" width="{w-10}" height="{h-10}" rx="2" fill="url(#tilled)" opacity=".8"/>')
    k = len(stages)
    for i, s in enumerate(stages):
        o += leaf_plant(x + w * (i + .5) / k, y + h / 2, s, 0.95)
    return o


def inserter(x, y, rot=0, ext=1.0):
    return (f'<g transform="translate({x} {y}) rotate({rot})"><rect x="-7" y="-7" width="14" height="14" rx="2" fill="#2a2c30"/><rect x="-5.5" y="-5.5" width="11" height="11" rx="1.5" fill="#5d636a"/>'
            f'<circle r="3.4" fill="#e5a823" stroke="#6c4b0b" stroke-width="1"/>'
            f'<path d="M0 0L0 {-14*ext}" stroke="#1d1d1d" stroke-width="5.5" stroke-linecap="round"/><path d="M0 0L0 {-14*ext}" stroke="#e5a823" stroke-width="3.5" stroke-linecap="round"/>'
            f'<path d="M-4 {-14*ext}h8" stroke="#d9d9d9" stroke-width="3" stroke-linecap="round"/><path d="M-4 {-14*ext-1}v-2.5M4 {-14*ext-1}v-2.5" stroke="#d9d9d9" stroke-width="1.5"/></g>')


def bundle(x, y, rot=0):
    return (f'<g transform="translate({x} {y}) rotate({rot})"><rect x="-6" y="-4.5" width="12" height="9" rx="2.5" fill="#000" opacity=".3" transform="translate(1.5 2)"/>'
            f'<rect x="-6" y="-4.5" width="12" height="9" rx="2.5" fill="#6faa3d" stroke="#2f5a1a" stroke-width="1"/><path d="M-3 -2L3 2M-3 2L3 -2" stroke="#3d7a22" stroke-width="1"/><circle cx="0" cy="0" r="1.8" fill="#e9f28c"/></g>')


def belt_h(x1, x2, y, items=True, flip=False):
    o = f'<rect x="{x1}" y="{y-16}" width="{x2-x1}" height="32" fill="url(#beltH)" stroke="#1d1f22" stroke-width="1"/>'
    if items:
        xx = x1 + 12
        while xx < x2 - 6:
            o += bundle(xx, y + (-7 if (int(xx) // 24) % 2 else 7))
            xx += 34
    return o


def belt_v(x, y1, y2, items=True, color='#6faa3d'):
    o = f'<rect x="{x-16}" y="{y1}" width="32" height="{y2-y1}" fill="url(#beltV)" stroke="#1d1f22" stroke-width="1"/>'
    if items:
        yy = y1 + 12
        while yy < y2 - 6:
            o += f'<g transform="translate({x+(-7 if (int(yy)//24)%2 else 7)} {yy})">' + bundle(0, 0, 90).replace('#6faa3d', '#d8d3c3').replace('#2f5a1a', '#6a6350').replace('#3d7a22', '#a79f88').replace('#e9f28c', '#c0392b') + '</g>'
            yy += 34
    return o


def pole(x, y, wires=()):
    o = ''
    for (tx, ty) in wires:
        mx, my = (x + tx) / 2, (y + ty) / 2 + 10
        o += f'<path d="M{x} {y}Q{mx} {my} {tx} {ty}" fill="none" stroke="#1c1612" stroke-width="1.3" opacity=".85"/>'
    o += (f'<ellipse cx="{x+3}" cy="{y+5}" rx="5" ry="3" fill="#000" opacity=".3"/><circle cx="{x}" cy="{y}" r="4.5" fill="#7a5530" stroke="#2c1d0e" stroke-width="1"/><path d="M{x-7} {y}H{x+7}" stroke="#4a3320" stroke-width="2.5"/>'
          f'<circle cx="{x-7}" cy="{y}" r="1.6" fill="#d9e8f2"/><circle cx="{x+7}" cy="{y}" r="1.6" fill="#d9e8f2"/>')
    return o


def turret(x, y, ang=0, rng=True):
    o = ''
    if rng:
        o += f'<circle cx="{x}" cy="{y}" r="110" fill="#e04545" opacity=".06" stroke="#e04545" stroke-opacity=".55" stroke-dasharray="6 6"/>'
    o += (f'<g transform="translate({x} {y})"><rect x="-14" y="-14" width="28" height="28" rx="4" fill="#1e2023" filter="url(#sh)"/><rect x="-12" y="-12" width="24" height="24" rx="3" fill="url(#gmd)"/>'
          f'<circle r="9" fill="#3d4247" stroke="#16181a" stroke-width="1.5"/><g transform="rotate({ang})"><rect x="2" y="-3.5" width="22" height="7" rx="1.5" fill="#202327" stroke="#000" stroke-width=".8"/><rect x="19" y="-4.5" width="7" height="9" fill="#3b3f44"/><rect x="-6" y="-6" width="12" height="12" rx="2" fill="#4a4f55" stroke="#16181a"/><rect x="-3" y="5" width="9" height="4" fill="#b8821a"/></g>'
          f'<circle cx="-9" cy="-9" r="1.5" fill="#c7cdd3"/><circle cx="9" cy="9" r="1.5" fill="#c7cdd3"/></g>')
    return o


def crate(x, y, s=28, rot=0):
    return (f'<g transform="translate({x} {y}) rotate({rot})"><rect x="{-s/2}" y="{-s/2}" width="{s}" height="{s}" fill="#000" opacity=".3" transform="translate(2 3)"/>'
            f'<rect x="{-s/2}" y="{-s/2}" width="{s}" height="{s}" fill="url(#gwood)" stroke="#4a3220" stroke-width="1.2"/><rect x="{-s/2+3}" y="{-s/2+3}" width="{s-6}" height="{s-6}" fill="none" stroke="#5e4226" stroke-width="1"/>'
            f'<path d="M{-s/2+3} {-s/2+3}L{s/2-3} {s/2-3}M{s/2-3} {-s/2+3}L{-s/2+3} {s/2-3}" stroke="#6a4a2b" stroke-width="1.6"/></g>')


def barrel(x, y, col='#5b6f87', fire=False):
    o = f'<ellipse cx="{x+2}" cy="{y+3}" rx="11" ry="11" fill="#000" opacity=".3"/><circle cx="{x}" cy="{y}" r="10" fill="{col}" stroke="#1d242c" stroke-width="1.4"/><circle cx="{x}" cy="{y}" r="7" fill="none" stroke="#fff" stroke-opacity=".3"/><circle cx="{x}" cy="{y}" r="5.5" fill="#2b323a"/>'
    if fire:
        o = f'<circle cx="{x}" cy="{y}" r="38" fill="url(#glowO)"/>' + o + f'<circle cx="{x}" cy="{y}" r="5.5" fill="#ff8a1f"/><circle cx="{x-1}" cy="{y-1}" r="3" fill="#ffd45a"/>'
    return o


def truck(x, y, rot=0, body='#d9d6cc', cab='#3f6e9c', label=''):
    # drawn facing +x; x,y = center
    o = f'<g transform="translate({x} {y}) rotate({rot})">'
    o += '<rect x="-46" y="-21" width="98" height="42" rx="6" fill="#000" opacity=".35" transform="translate(4 6)"/>'
    o += '<rect x="-44" y="-18" width="22" height="5" rx="2" fill="#16181a"/><rect x="-44" y="13" width="22" height="5" rx="2" fill="#16181a"/><rect x="18" y="-18" width="20" height="5" rx="2" fill="#16181a"/><rect x="18" y="13" width="20" height="5" rx="2" fill="#16181a"/>'
    o += f'<rect x="-46" y="-16" width="64" height="32" rx="3" fill="{body}" stroke="#1c1d1f" stroke-width="1.4"/>'
    for i in range(1, 7):
        o += f'<path d="M{-46+i*9} -16V16" stroke="#000" stroke-opacity=".13"/>'
    o += '<rect x="-40" y="-11" width="30" height="22" rx="2" fill="#fff" opacity=".18"/>'
    if label:
        o += f'<text x="-20" y="3" font-family="Titillium Web,sans-serif" font-size="9" font-weight="700" text-anchor="middle" fill="#333">{label}</text>'
    o += f'<rect x="18" y="-15" width="28" height="30" rx="5" fill="{cab}" stroke="#1c1d1f" stroke-width="1.4"/>'
    o += '<rect x="34" y="-12" width="9" height="24" rx="2" fill="#a6d4ee" stroke="#1c1d1f" stroke-width="1"/><path d="M36 -10L40 -4" stroke="#fff" stroke-width="1.2" opacity=".8"/>'
    o += '<rect x="21" y="-12" width="12" height="24" rx="2" fill="#fff" opacity=".1"/>'
    o += '<circle cx="48" cy="-10" r="3" fill="#fff6c4"/><circle cx="48" cy="10" r="3" fill="#fff6c4"/>'
    o += '<circle cx="62" cy="-10" r="16" fill="#ffe9a0" opacity=".13"/><circle cx="62" cy="10" r="16" fill="#ffe9a0" opacity=".13"/>'
    o += '</g>'
    return o


def car_police(x, y, rot=0):
    o = f'<g transform="translate({x} {y}) rotate({rot})"><rect x="-26" y="-14" width="54" height="30" rx="8" fill="#000" opacity=".35" transform="translate(3 5)"/>'
    o += '<rect x="-22" y="-14" width="14" height="4" rx="1.5" fill="#16181a"/><rect x="-22" y="10" width="14" height="4" rx="1.5" fill="#16181a"/><rect x="10" y="-14" width="14" height="4" rx="1.5" fill="#16181a"/><rect x="10" y="10" width="14" height="4" rx="1.5" fill="#16181a"/>'
    o += '<rect x="-26" y="-12" width="52" height="24" rx="7" fill="#f2f2f2" stroke="#1c1d1f" stroke-width="1.4"/><rect x="-6" y="-12" width="20" height="24" fill="#1d2a3a"/>'
    o += '<rect x="-26" y="-12" width="16" height="24" rx="6" fill="#1d2a3a" opacity=".9"/><rect x="-5" y="-9" width="17" height="18" rx="3" fill="#8fb9d6" opacity=".9"/>'
    o += '<rect x="2" y="-9" width="6" height="18" fill="#1d2a3a" opacity=".25"/><rect x="-2" y="-9" width="6" height="8" fill="#e04545"/><rect x="-2" y="1" width="6" height="8" fill="#4a8dff"/>'
    o += '<circle cx="1" cy="-5" r="22" fill="url(#glowR)" opacity=".5"/><circle cx="1" cy="5" r="22" fill="url(#glowB)" opacity=".5"/>'
    o += '<circle cx="24" cy="-8" r="2.4" fill="#fff6c4"/><circle cx="24" cy="8" r="2.4" fill="#fff6c4"/></g>'
    return o


def pawn(x, y, skin='#e0b48a', hair='#3a2a1c', cloth='#3c6ea0', cloth2='#274a6e', hat=None, tool=None, sc=1.3, facing='S'):
    o = f'<g transform="translate({x} {y}) scale({sc})">'
    o += '<ellipse cx="2" cy="9" rx="11" ry="5" fill="#000" opacity=".32"/>'
    o += '<ellipse cx="-4" cy="11" rx="3" ry="2" fill="#262626"/><ellipse cx="4" cy="11" rx="3" ry="2" fill="#262626"/>'
    o += f'<ellipse cx="0" cy="4" rx="9" ry="6" fill="{cloth}" stroke="#111" stroke-width="1"/><ellipse cx="0" cy="5" rx="4.5" ry="3.2" fill="{cloth2}" opacity=".75"/>'
    o += f'<circle cx="-9.5" cy="5" r="3" fill="{skin}" stroke="#111" stroke-width=".8"/><circle cx="9.5" cy="5" r="3" fill="{skin}" stroke="#111" stroke-width=".8"/>'
    if tool == 'wrench':
        o += '<path d="M10 4l8 -7" stroke="#222" stroke-width="3.5" stroke-linecap="round"/><path d="M10 4l8 -7" stroke="#c9ced3" stroke-width="2" stroke-linecap="round"/><circle cx="19" cy="-8" r="3" fill="none" stroke="#c9ced3" stroke-width="1.8"/>'
    if tool == 'bat':
        o += '<path d="M10 3l10 -12" stroke="#222" stroke-width="4.6" stroke-linecap="round"/><path d="M10 3l10 -12" stroke="#b98a55" stroke-width="3" stroke-linecap="round"/>'
    if tool == 'fork':
        o += '<path d="M10 6L10 -18" stroke="#3b2a18" stroke-width="2.4"/><path d="M6 -18v-6M10 -18v-7M14 -18v-6M6 -18h8" stroke="#b9bfc5" stroke-width="1.5" fill="none"/>'
    if tool == 'box':
        o += '<rect x="-9" y="2" width="18" height="12" rx="1.5" fill="#b78a56" stroke="#5a3f21" stroke-width="1"/><path d="M0 2V14" stroke="#e8e0cf" stroke-width="2"/>'
    if tool == 'gun':
        o += '<path d="M10 5L22 -2" stroke="#111" stroke-width="3.4" stroke-linecap="round"/>'
    o += f'<circle cx="0" cy="-4" r="6.8" fill="{skin}" stroke="#111" stroke-width="1"/>'
    o += f'<path d="M-7 -4A7 7 0 0 1 7 -4Q3 -7.5 0 -7 Q-3 -7.5 -7 -4Z" fill="{hair}" stroke="#111" stroke-width=".8"/><path d="M-7 -4Q-8 1 -5.5 2.5M7 -4Q8 1 5.5 2.5" stroke="{hair}" stroke-width="1.6" fill="none"/>'
    o += '<circle cx="-2.5" cy="-2.2" r=".9" fill="#111"/><circle cx="2.5" cy="-2.2" r=".9" fill="#111"/><path d="M-1.4 .6Q0 1.4 1.4 .6" stroke="#8a4b3a" stroke-width=".7" fill="none"/>'
    if hat == 'hardhat':
        o += '<path d="M-7.6 -5A7.6 7.6 0 0 1 7.6 -5L8.6 -3H-8.6Z" fill="#f0a020" stroke="#111" stroke-width="1"/><path d="M-1.5 -11V-5M1.5 -11V-5" stroke="#b36e0a" stroke-width="1"/><path d="M-8.8 -3H8.8" stroke="#111" stroke-width="1.2"/>'
    if hat == 'bandana':
        o += '<path d="M-7 -5.5H7L6.6 -3.2H-6.6Z" fill="#b8302c" stroke="#111" stroke-width=".8"/><path d="M-7 -4.5l-3 2l2.6 1" fill="#b8302c" stroke="#111" stroke-width=".7"/>'
    if hat == 'cap':
        o += '<path d="M-7.4 -5A7.4 7.4 0 0 1 7.4 -5Z" fill="#1c2f4a" stroke="#111" stroke-width="1"/><path d="M-6 -4.5h12l1 2.2h-14Z" fill="#12203a" stroke="#111" stroke-width=".8"/><circle cx="0" cy="-7.8" r="1.4" fill="#e5c84a"/>'
    if hat == 'straw':
        o += '<ellipse cx="0" cy="-5" rx="11.5" ry="10" fill="#d4b86a" stroke="#5a4a1a" stroke-width="1"/><ellipse cx="0" cy="-6" rx="6" ry="5" fill="#c4a550" stroke="#5a4a1a" stroke-width=".8"/><path d="M-6 -6Q0 -4 6 -6" stroke="#7a2e22" stroke-width="1.4" fill="none"/>'
    o += '</g>'
    return o


def label(x, y, text, size=11, fill='#fff', anchor='middle'):
    return f'<text x="{x}" y="{y}" font-family="Titillium Web,sans-serif" font-size="{size}" font-weight="600" text-anchor="{anchor}" fill="{fill}" stroke="#000" stroke-width="3" stroke-opacity=".75" paint-order="stroke" stroke-linejoin="round">{text}</text>'


def alert(x, y, col='#e04545', ch='!'):
    return (f'<g transform="translate({x} {y})"><path d="M0 -12L11 8H-11Z" fill="{col}" stroke="#2a0d0d" stroke-width="1.5" stroke-linejoin="round" filter="url(#sh2)"/>'
            f'<text y="6" font-family="Titillium Web,sans-serif" font-size="13" font-weight="700" text-anchor="middle" fill="#fff">{ch}</text></g>')


def wall_h(x1, x2, y, t=12, gaps=()):
    segs = []; cur = x1
    for (g1, g2) in sorted(gaps):
        if g1 > cur: segs.append((cur, g1))
        cur = g2
    if cur < x2: segs.append((cur, x2))
    return ''.join(f'<rect x="{a}" y="{y-t/2}" width="{b-a}" height="{t}" fill="url(#stone)" stroke="#232425" stroke-width="1.4"/><rect x="{a}" y="{y-t/2}" width="{b-a}" height="2" fill="#fff" opacity=".18"/>' for a, b in segs)


def wall_v(x, y1, y2, t=12, gaps=()):
    segs = []; cur = y1
    for (g1, g2) in sorted(gaps):
        if g1 > cur: segs.append((cur, g1))
        cur = g2
    if cur < y2: segs.append((cur, y2))
    return ''.join(f'<rect x="{x-t/2}" y="{a}" width="{t}" height="{b-a}" fill="url(#stone)" stroke="#232425" stroke-width="1.4"/><rect x="{x-t/2}" y="{a}" width="2" height="{b-a}" fill="#fff" opacity=".18"/>' for a, b in segs)


def door_h(x1, x2, y):
    return f'<rect x="{x1+2}" y="{y-5}" width="{x2-x1-4}" height="10" fill="#7a5530" stroke="#2b1c0c" stroke-width="1.2"/><rect x="{x1+4}" y="{y-3}" width="{x2-x1-8}" height="6" fill="#8d6538" opacity=".7"/><circle cx="{x2-8}" cy="{y}" r="1.6" fill="#e5c84a"/>'


def door_v(x, y1, y2):
    return f'<rect x="{x-5}" y="{y1+2}" width="10" height="{y2-y1-4}" fill="#7a5530" stroke="#2b1c0c" stroke-width="1.2"/><rect x="{x-3}" y="{y1+4}" width="6" height="{y2-y1-8}" fill="#8d6538" opacity=".7"/><circle cx="{x}" cy="{y2-8}" r="1.6" fill="#e5c84a"/>'


def window_h(x1, x2, y):
    return f'<rect x="{x1}" y="{y-6}" width="{x2-x1}" height="12" fill="#232425"/><rect x="{x1+2}" y="{y-4}" width="{x2-x1-4}" height="8" fill="#a9d4e6"/><path d="M{x1+4} {y+2}L{x1+14} {y-3}" stroke="#fff" stroke-width="1.4" opacity=".7"/><path d="M{(x1+x2)/2} {y-4}V{y+4}" stroke="#232425" stroke-width="1.4"/>'


def window_v(x, y1, y2):
    return f'<rect x="{x-6}" y="{y1}" width="12" height="{y2-y1}" fill="#232425"/><rect x="{x-4}" y="{y1+2}" width="8" height="{y2-y1-4}" fill="#a9d4e6"/><path d="M{x-3} {y1+4}L{x+3} {y1+14}" stroke="#fff" stroke-width="1.4" opacity=".7"/>'


def wrap(title, body, w=1280, h=800, extra_html='', font_link=True):
    link = '<link href="https://fonts.googleapis.com/css2?family=Titillium+Web:wght@400;600;700&display=swap" rel="stylesheet">' if font_link else ''
    return f'''<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>{title}</title>
<script src="./support.js"></script>
</head>
<body>
<x-dc>
<helmet>
{link}
<style>body{{margin:0}}</style>
</helmet>
<div style="width:{w}px;height:{h}px;position:relative;overflow:hidden;background:#222;font-family:'Titillium Web',sans-serif;color:#e8e6e0">
{body}
{extra_html}
</div>
</x-dc>
<script type="text/x-dc" data-dc-script data-props='{{"$preview":{{"width":{w},"height":{h}}}}}'>
class Component extends DCLogic {{
renderVals() {{ return {{}}; }}
}}
</script>
</body>
</html>
'''
