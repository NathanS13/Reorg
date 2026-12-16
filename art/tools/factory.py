from lib import *

R.seed(21)
s = []
s.append('<svg width="1280" height="800" viewBox="0 0 1280 800" role="img" aria-label="Factorio-style top-down view of a drug factory compound: greenhouse, belts, dryer, cooker, packager, turrets, a truck loading on the road, a farm and rival turf">')
s.append(DEFS)
s.append('<defs><pattern id="roof" width="20" height="12" patternUnits="userSpaceOnUse"><rect width="20" height="12" fill="#6e5a50"/><path d="M0 .5H20M10 .5V6M0 6.5H20M0 6.5V12" stroke="#3f322c" stroke-width="1"/><rect y="1" width="20" height="4" fill="#fff" opacity=".05"/></pattern></defs>')
# ground
s.append(grass(0, 0, 1280, 800))
s.append('<g filter="url(#rough)" opacity=".9"><rect x="700" y="536" width="130" height="40" fill="#8a6c47"/></g>')
s.append(dirt(990, 330, 280, 8, '#8a6c47'))
# road
s.append('<rect x="0" y="544" width="1280" height="16" fill="#a9aaa5"/><rect x="0" y="640" width="1280" height="16" fill="#a9aaa5"/>')
s.append('<path d="M0 552H1280M0 648H1280" stroke="#7d7e79"/>')
s.append('<rect x="0" y="560" width="1280" height="80" fill="url(#asph)"/>')
s.append('<g filter="url(#rough)" opacity=".5"><ellipse cx="520" cy="596" rx="80" ry="12" fill="#2a2c2e"/><ellipse cx="1040" cy="622" rx="60" ry="9" fill="#2a2c2e"/></g>')
s.append('<path d="M0 600H1280" stroke="#e8c13a" stroke-width="3" stroke-dasharray="26 18"/><path d="M0 562H1280M0 638H1280" stroke="#d8d8d0" stroke-width="2" opacity=".8"/>')
# dock apron hazard
s.append('<rect x="728" y="544" width="48" height="16" fill="url(#hazard)"/>')
# compound pad
s.append(concrete(32, 96, 928, 448, 9))
# greenhouse
s.append('<rect x="64" y="128" width="288" height="160" fill="#8b6c47"/>')
s.append(dirt(64, 128, 288, 160, '#7e6340'))
s.append('<rect x="64" y="128" width="288" height="160" fill="#bfe3ee" opacity=".16"/>')
for gx in range(64, 353, 48):
    s.append(f'<path d="M{gx} 128V288" stroke="#e8f4f8" stroke-opacity=".5" stroke-width="1.4"/>')
s.append('<rect x="64" y="128" width="288" height="160" fill="none" stroke="#dfeff3" stroke-width="3"/><rect x="64" y="128" width="288" height="160" fill="none" stroke="#6d8794" stroke-width="1" transform="translate(2 2)"/>')
# pipes first (under things)
s.append(pipe([(900, 130), (900, 114), (208, 114), (208, 150)]))
s.append('<g>' + ''.join(f'<rect x="{px-3}" y="{py-6}" width="6" height="12" fill="#6ab4de" stroke="#1b3a52" stroke-width="1"/>' for px, py in [(650, 114), (420, 114)]) + '</g>')
# beds + inserters
for bx in (80, 216):
    s.append(planter(bx, 140, 120, 36, stages=(3, 2, 3, 1)))
    s.append(planter(bx, 240, 120, 36, stages=(1, 2, 3, 3)))
s.append(sprinkler(208, 158)); s.append(sprinkler(208, 258))
s.append(barrel(344, 280, '#3f86b8'))
# belts
s.append(belt_h(72, 456, 208))
for cx in (140, 276):
    s.append(inserter(cx, 184, 180)); s.append(inserter(cx, 232, 0))
# machines
s.append(inserter(468, 208, 90))
s.append(dryer(480, 160))
s.append(inserter(588, 208, 90))
s.append(belt_h(600, 680, 208))
s.append(inserter(692, 208, 90))
s.append(cooker(704, 160))
s.append(inserter(752, 268, 180))
s.append(belt_v(752, 280, 328))
s.append(inserter(752, 340, 180))
s.append(packager(704, 352))
s.append(inserter(752, 460, 180))
s.append(belt_v(752, 472, 556))
s.append(inserter(752, 568, 180, 0.9))
# ghost
s.append('<g><rect x="480" y="352" width="96" height="96" fill="#4aa3ff" fill-opacity=".22" stroke="#6cb8ff" stroke-width="2" stroke-dasharray="7 5"/>'
         '<path d="M480 352H576V448H480Z" fill="none"/><g opacity=".55">' + packager(480, 352).replace('filter="url(#sh)"', '') + '</g>'
         '<rect x="480" y="352" width="96" height="96" fill="#4aa3ff" fill-opacity=".25" stroke="#8ccaff" stroke-width="2" stroke-dasharray="7 5"/></g>')
s.append(label(528, 344, 'PACKAGER  ·  R to rotate', 11, '#bfe0ff'))
# storage
for (cx, cy, r) in [(110, 410, 4), (142, 408, -6), (126, 440, 3), (170, 436, 0), (112, 474, -3), (150, 470, 7)]:
    s.append(crate(cx, cy, 28, r))
s.append('<rect x="190" y="394" width="64" height="40" rx="3" fill="#1e2023" filter="url(#sh)"/><rect x="192" y="396" width="60" height="36" rx="2" fill="url(#gy)"/><path d="M192 414H252" stroke="#7a5510" stroke-width="1.5"/><circle cx="222" cy="414" r="3" fill="#2a2c30"/>')
s.append(label(222, 448, 'Buffer chest', 10, '#e8e6e0'))
# generator
s.append(base(864, 400, 64, 96, 'gmd'))
s.append('<circle cx="896" cy="428" r="18" fill="#2a2d31"/><circle cx="896" cy="428" r="14" fill="#3b4046"/>' +
         ''.join(f'<ellipse cx="896" cy="428" rx="13" ry="3.6" transform="rotate({a} 896 428)" fill="#8a949c" stroke="#1d1f22" stroke-width=".8"/>' for a in (0, 60, 120)) +
         '<circle cx="896" cy="428" r="3" fill="#e5a823"/>')
s.append('<circle cx="896" cy="468" r="14" fill="#2a2d31"/><circle cx="896" cy="468" r="10" fill="#3b4046"/>' + ''.join(f'<ellipse cx="896" cy="468" rx="9" ry="2.6" transform="rotate({a} 896 468)" fill="#8a949c" stroke="#1d1f22" stroke-width=".6"/>' for a in (30, 90, 150)))
s.append('<path d="M872 412l8 -10l-3 8h6l-8 10l3 -8Z" fill="#f0d23a" stroke="#6b5a10" stroke-width=".8"/>')
# water tank
s.append('<circle cx="905" cy="157" r="30" fill="#000" opacity=".35"/><circle cx="902" cy="152" r="30" fill="url(#tank)" stroke="#2a2d31" stroke-width="2"/><circle cx="902" cy="152" r="22" fill="#4aa3d9" opacity=".55" stroke="#1b3a52"/><path d="M890 150q6 -6 12 0t12 0" stroke="#fff" stroke-width="1.6" fill="none" opacity=".8"/><circle cx="902" cy="152" r="5" fill="#3b4046" stroke="#16181a"/>')
# walls
s.append(wall_h(32, 960, 96))
s.append(wall_v(32, 96, 544)); s.append(wall_v(960, 96, 544))
s.append(wall_h(32, 960, 544, gaps=[(736, 800)]))
s.append('<rect x="736" y="538" width="6" height="12" fill="#b8821a"/><rect x="794" y="538" width="6" height="12" fill="#b8821a"/>')
# poles + wires
s.append(pole(440, 138, [(640, 138), (440, 300)]))
s.append(pole(640, 138, [(850, 300)]))
s.append(pole(440, 300, [(240, 300)]))
s.append(pole(240, 300, [])); s.append(pole(850, 300, [(896, 400)]))
s.append('<circle cx="440" cy="138" r="26" fill="url(#glowO)" opacity=".25"/><circle cx="640" cy="138" r="26" fill="url(#glowO)" opacity=".25"/>')
# turrets
s.append(turret(60, 516, -40)); s.append(turret(932, 120, 20)); s.append(turret(932, 516, 200))
s.append(label(60, 548, 'Gun turret', 10));
# pawns
s.append(pawn(612, 316, '#e0b48a', '#2f241a', '#d8cba5', '#8a7f5a', 'hardhat', 'wrench'))
s.append(label(612, 348, 'You', 11))
s.append(pawn(436, 336, '#8a5a3a', '#14100c', '#3c6ea0', '#274a6e', 'hardhat', 'box'))
s.append(label(436, 368, 'Rio  (building)', 11, '#9fd0ff'))
s.append(pawn(672, 520, '#d8aa80', '#222', '#27303a', '#444d57', 'cap', 'gun'))
s.append(label(672, 552, 'Guard', 10, '#ffd7a0'))
# vehicles
s.append(truck(748, 596, 0, '#d9d6cc', '#3f6e9c', 'SUDS&amp;DUDS'))
s.append(car_police(330, 622, 0))
s.append('<circle cx="330" cy="622" r="120" fill="#4a8dff" opacity=".05" stroke="#4a8dff" stroke-opacity=".5" stroke-dasharray="4 6"/>')
s.append(alert(330, 575, '#e04545'))
# cheap sedan
s.append('<g transform="translate(980 582)"><rect x="-24" y="-12" width="52" height="26" rx="7" fill="#000" opacity=".35" transform="translate(3 5)"/><rect x="-24" y="-12" width="48" height="24" rx="7" fill="#8f3a3a" stroke="#1c1d1f" stroke-width="1.4"/><rect x="-8" y="-9" width="22" height="18" rx="3" fill="#a6d4ee" opacity=".9"/><rect x="-24" y="-12" width="12" height="24" rx="6" fill="#6f2b2b"/></g>')
# farm
s.append('<rect x="990" y="72" width="276" height="250" fill="#6a4d2e" opacity=".35" filter="url(#rough)"/>')
for r in range(6):
    y = 96 + r * 36
    s.append(f'<rect x="1010" y="{y}" width="232" height="22" rx="3" fill="url(#tilled)" stroke="#2c1d10" stroke-width="1"/>')
    for k in range(7):
        s.append(leaf_plant(1026 + k * 34, y + 11, R.choice([1, 2, 2, 3]), .8))
s.append('<rect x="990" y="72" width="276" height="250" fill="url(#chain)"/><rect x="990" y="72" width="276" height="250" fill="none" stroke="#3b3d40" stroke-width="2" stroke-dasharray="3 7"/>')
# tractor
s.append('<g transform="translate(1180 312)"><rect x="-30" y="-14" width="70" height="36" rx="4" fill="#000" opacity=".35" transform="translate(4 6)"/><rect x="-28" y="-18" width="16" height="10" rx="3" fill="#15171a"/><rect x="-28" y="12" width="16" height="10" rx="3" fill="#15171a"/><rect x="12" y="-14" width="10" height="7" rx="2" fill="#15171a"/><rect x="12" y="11" width="10" height="7" rx="2" fill="#15171a"/>'
         '<rect x="-24" y="-12" width="60" height="28" rx="4" fill="#4c8a34" stroke="#1c2a14" stroke-width="1.4"/><rect x="-14" y="-8" width="20" height="20" rx="3" fill="#c9e4f2" opacity=".85" stroke="#1c2a14"/><rect x="14" y="-10" width="20" height="24" rx="3" fill="#3d7229"/><path d="M20 -6V10M25 -6V10M30 -6V10" stroke="#2a4f1a" stroke-width="1.2"/></g>')
s.append(pawn(1090, 336, '#c8946a', '#5a4020', '#6b5a3a', '#4a3e26', 'straw', 'fork'))
s.append(label(1090, 368, 'Farmer Hobbs', 10, '#ffe3a0'))
s.append(alert(1090, 300, '#e0a030'))
# rival lot
s.append(concrete(990, 380, 276, 160, 5))
s.append('<rect x="1000" y="388" width="256" height="10" fill="#4c4e52" stroke="#232425"/>')
s.append('<g filter="url(#rough)" opacity=".85"><rect x="1010" y="400" width="80" height="26" fill="#b8302c"/><rect x="1100" y="402" width="70" height="22" fill="#e0a030"/><rect x="1176" y="400" width="66" height="26" fill="#3f86b8"/></g>')
s.append('<text x="1050" y="420" font-family="Titillium Web" font-size="16" font-weight="700" fill="#fff" text-anchor="middle" transform="rotate(-3 1050 420)">VANCE</text><text x="1135" y="418" font-family="Titillium Web" font-size="14" font-weight="700" fill="#222" text-anchor="middle">X X</text>')
s.append(barrel(1030, 480, '#6a6f75', True)); s.append(barrel(1214, 500, '#7a4a3a'))
s.append(crate(1100, 505, 26, 8)); s.append(crate(1128, 510, 24, -10))
s.append(pawn(1070, 462, '#d8aa80', '#111', '#8a2a26', '#5a1816', 'bandana', 'bat'))
s.append(pawn(1150, 470, '#8a5a3a', '#111', '#222', '#111', 'bandana', 'bat'))
s.append(pawn(1190, 450, '#e8c8a0', '#6a4a20', '#8a2a26', '#5a1816', 'bandana', None))
s.append(label(1130, 536, 'THE VANCE CREW', 11, '#ff9c94'))
s.append(alert(1130, 410, '#e04545'))
# shops (roofs)
for (rx, ry, rw, rh, name) in [(96, 668, 270, 82, 'SUDS &amp; DUDS LAUNDRY'), (430, 672, 170, 78, 'MARIO\'S PIZZA')]:
    s.append(f'<rect x="{rx}" y="{ry}" width="{rw}" height="{rh}" fill="#000" opacity=".35" transform="translate(5 7)"/><rect x="{rx}" y="{ry}" width="{rw}" height="{rh}" fill="url(#roof)" stroke="#2a201b" stroke-width="2"/><rect x="{rx}" y="{ry}" width="{rw}" height="6" fill="#2a201b"/>')
    s.append(f'<rect x="{rx+rw/2-60}" y="{ry+rh-30}" width="120" height="20" rx="2" fill="#f2efe4" stroke="#2a201b"/><text x="{rx+rw/2}" y="{ry+rh-16}" font-family="Titillium Web" font-size="11" font-weight="700" text-anchor="middle" fill="#3a2f2a">{name}</text>')
s.append('<g><rect x="136" y="684" width="34" height="34" fill="#9aa1a8" stroke="#2a201b"/><circle cx="153" cy="701" r="11" fill="#555b62" stroke="#1d1f22"/><circle cx="153" cy="701" r="6" fill="#8a949c"/><rect x="200" y="690" width="40" height="24" fill="#b6bdc3" stroke="#2a201b"/><path d="M204 694V710M212 694V710M220 694V710M228 694V710" stroke="#7d848b"/></g>')
s.append('<g><rect x="470" y="690" width="40" height="30" fill="#9aa1a8" stroke="#2a201b"/><circle cx="490" cy="705" r="10" fill="#555b62" stroke="#1d1f22"/></g>')
s.append(alert(246, 660, '#e0a030', '$'))
# trees
for (tx, ty, tr) in [(1230, 650, 26), (1120, 700, 22), (990, 690, 20), (30, 600, 18), (50, 40, 24), (1000, 36, 22)]:
    s.append(f'<circle cx="{tx+5}" cy="{ty+7}" r="{tr}" fill="#000" opacity=".3"/><circle cx="{tx}" cy="{ty}" r="{tr}" fill="#3e6a2a" stroke="#244018"/><circle cx="{tx-6}" cy="{ty-6}" r="{tr*.6:.0f}" fill="#4f8236"/><circle cx="{tx+7}" cy="{ty+4}" r="{tr*.45:.0f}" fill="#356022"/>')
# grain
s.append('<rect width="1280" height="800" filter="url(#grain)" opacity=".16" style="mix-blend-mode:multiply"/>')
s.append('<rect width="1280" height="800" fill="#ffe9b0" opacity=".05"/>')
s.append('</svg>')
svg = ''.join(s)

PANEL = 'background:#313031;border:2px solid #121212;box-shadow:inset 0 0 0 2px #5b5a5b,inset 0 0 0 3px #1e1e1e,0 4px 10px rgba(0,0,0,.5);'


def slot(n, icon, on=False):
    ring = '#e39827' if on else '#1b1b1b'
    return (f'<div style="width:46px;height:46px;box-sizing:border-box;background:#3d3c3d;border:2px solid {ring};box-shadow:inset 0 0 0 1px #6a696a;position:relative;display:flex;align-items:center;justify-content:center">'
            f'<span style="position:absolute;left:3px;top:1px;font-size:10px;color:#cfcbc3">{n}</span>{icon}</div>')


def ico(inner): return f'<svg width="30" height="30" viewBox="0 0 30 30">{inner}</svg>'


icons = [
    ico('<rect x="3" y="9" width="24" height="12" fill="#474a50" stroke="#1d1f22"/><path d="M9 11l4 4l-4 4M17 11l4 4l-4 4" stroke="#e5a823" stroke-width="2.2" fill="none"/>'),
    ico('<rect x="8" y="18" width="12" height="9" fill="#5d636a" stroke="#1d1f22"/><path d="M14 20V6" stroke="#e5a823" stroke-width="4" stroke-linecap="round"/><path d="M10 5h8" stroke="#ddd" stroke-width="3"/>'),
    ico('<path d="M4 22H16V8H26" stroke="#1b3a52" stroke-width="8" fill="none"/><path d="M4 22H16V8H26" stroke="#3f9ad1" stroke-width="5" fill="none"/>'),
    ico('<rect x="3" y="8" width="24" height="14" rx="2" fill="#a67a4a" stroke="#2a2018"/><circle cx="9" cy="15" r="3.5" fill="#5aa032"/><circle cx="15" cy="15" r="3.5" fill="#7dbb45"/><circle cx="21" cy="15" r="3.5" fill="#5aa032"/>'),
    ico('<rect x="3" y="3" width="24" height="24" rx="3" fill="#8a9097" stroke="#1d1f22"/><rect x="7" y="7" width="16" height="12" fill="#2b2d30"/><path d="M8 10H22M8 13H22M8 16H22" stroke="#ffb347" stroke-width="1.4"/>'),
    ico('<rect x="3" y="3" width="24" height="24" rx="3" fill="#6a7077" stroke="#1d1f22"/><circle cx="15" cy="15" r="9" fill="#cfd5da" stroke="#2a2d31"/><circle cx="15" cy="15" r="3.5" fill="#3b4046"/>'),
    ico('<rect x="3" y="3" width="24" height="24" rx="3" fill="#8a9097" stroke="#1d1f22"/><rect x="5" y="12" width="20" height="7" fill="url(#beltH)"/><rect x="8" y="13" width="5" height="5" fill="#b78a56"/><rect x="17" y="13" width="5" height="5" fill="#b78a56"/>'),
    ico('<circle cx="14" cy="16" r="9" fill="#3d4247" stroke="#16181a" stroke-width="1.5"/><rect x="14" y="13" width="14" height="6" fill="#202327"/>'),
    ico('<circle cx="15" cy="15" r="5" fill="#7a5530" stroke="#2c1d0e"/><path d="M4 15H26" stroke="#4a3320" stroke-width="3"/>'),
    ico('<rect x="3" y="8" width="24" height="14" fill="url(#stone)" stroke="#232425"/>'),
]
hotbar = ''.join(slot((i + 1) % 10, ic, i == 6) for i, ic in enumerate(icons))

hud = f'''
<div style="position:absolute;left:12px;top:12px;width:236px;{PANEL}padding:8px 10px;box-sizing:border-box;font-size:13px">
<div style="display:flex;justify-content:space-between;align-items:baseline"><span style="color:#e39827;font-weight:700;letter-spacing:.06em;font-size:11px">COMPANY FUNDS</span><span style="font-size:10px;color:#a9a6a0">shared wallet</span></div>
<div style="font-size:26px;font-weight:700;color:#f2e6c0;line-height:1.1">$48,210</div>
<div style="color:#8fe39f;font-size:12px">▲ $312 / min &nbsp;·&nbsp; <span style="color:#c9c5bb">output 42/min</span></div>
<div style="height:1px;background:#1a1a1a;margin:7px 0 6px;box-shadow:0 1px 0 #5b5a5b"></div>
<div style="display:flex;justify-content:space-between;font-size:11px;color:#c9c5bb"><span>HEAT · Eastside</span><span style="color:#ff8a7a;font-weight:700">ELEVATED</span></div>
<div style="display:flex;gap:3px;margin-top:4px"><span style="flex:1;height:10px;background:#d9534a;box-shadow:inset 0 0 0 1px #1a1a1a"></span><span style="flex:1;height:10px;background:#d9534a;box-shadow:inset 0 0 0 1px #1a1a1a"></span><span style="flex:1;height:10px;background:#d9534a;box-shadow:inset 0 0 0 1px #1a1a1a"></span><span style="flex:1;height:10px;background:#1d1d1d;box-shadow:inset 0 0 0 1px #5b5a5b"></span><span style="flex:1;height:10px;background:#1d1d1d;box-shadow:inset 0 0 0 1px #5b5a5b"></span></div>
</div>
<div style="position:absolute;left:262px;top:12px;width:250px;{PANEL}padding:8px 10px;box-sizing:border-box;font-size:12px;line-height:1.45">
<div style="color:#e39827;font-weight:700;letter-spacing:.06em;font-size:11px;margin-bottom:1px">ALERTS</div>
<div><span style="color:#ff6a5a">▲</span> Det. Hale patrolling Elm St</div>
<div><span style="color:#ffb347">▲</span> Turret NW low on ammo</div>
<div><span style="color:#ffb347">▲</span> Hobbs wants your east well</div>
</div>
<div style="position:absolute;right:12px;top:12px;width:172px;{PANEL}padding:6px;box-sizing:border-box">
<div style="position:relative;width:158px;height:158px;background:#314a2b;box-shadow:inset 0 0 0 1px #111;overflow:hidden">
<div style="position:absolute;left:0;top:112px;width:158px;height:14px;background:#46484b"></div>
<div style="position:absolute;left:12px;top:19px;width:112px;height:92px;background:#7c7e79;box-shadow:inset 0 0 0 2px #4d4f4c"></div>
<div style="position:absolute;left:19px;top:30px;width:30px;height:20px;background:#6aa63a"></div>
<div style="position:absolute;left:58px;top:30px;width:12px;height:12px;background:#e5a823"></div>
<div style="position:absolute;left:84px;top:30px;width:12px;height:12px;background:#9aa2aa"></div>
<div style="position:absolute;left:84px;top:50px;width:12px;height:12px;background:#b78a56"></div>
<div style="position:absolute;left:129px;top:15px;width:26px;height:34px;background:#6a4d2e"></div>
<div style="position:absolute;left:129px;top:55px;width:26px;height:20px;background:#8a2a26"></div>
<div style="position:absolute;left:68px;top:66px;width:5px;height:5px;background:#fff;border-radius:50%"></div>
<div style="position:absolute;left:51px;top:61px;width:5px;height:5px;background:#4a8dff;border-radius:50%"></div>
<div style="position:absolute;left:40px;top:118px;width:5px;height:5px;background:#4a8dff;border-radius:50%"></div>
<div style="position:absolute;left:52px;top:70px;width:70px;height:50px;border:1.5px solid #fff;opacity:.9"></div>
</div>
</div>
<div style="position:absolute;right:12px;top:190px;{PANEL}padding:6px 10px;font-size:12px;display:flex;gap:12px"><span><span style="color:#e39827">●</span> Rio</span><span><span style="color:#fff">●</span> You</span><span style="color:#a9a6a0">Day 14 · 23:40</span></div>
<div style="position:absolute;left:50%;transform:translateX(-50%);bottom:10px;{PANEL}padding:7px;display:flex;gap:4px">{hotbar}</div>
<div style="position:absolute;left:12px;bottom:10px;width:292px;{PANEL}padding:8px 10px;box-sizing:border-box;font-size:12px;line-height:1.45">
<div style="color:#e39827;font-weight:700;letter-spacing:.06em">PACKAGER</div><div style="color:#c9c5bb">Boxes finished product. 6 items/min · 90 kW<br><span style="color:#8fe39f">Placing at belt end: input aligned ✓</span></div>
</div>
<div style="position:absolute;right:12px;bottom:10px;width:292px;{PANEL}padding:8px 10px;box-sizing:border-box;font-size:12px;line-height:1.45">
<div style="color:#e39827;font-weight:700;letter-spacing:.06em">VAN 1 · SUDS &amp; DUDS</div><div style="color:#c9c5bb">Loading 38/50 boxes · escort armed<br><span style="color:#ffb347">Next drop: Eastside · est. $2,140</span></div>
</div>
'''
open('/tmp/claude-0/s/183111685577/scratchpad/art/project/Factory.dc.html', 'w').write(wrap('Factory view', svg, extra_html=hud))
print(len(svg))
