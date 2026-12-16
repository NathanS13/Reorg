from lib import *

R.seed(5)
s = ['<svg width="1280" height="720" viewBox="0 0 1280 720" role="img" aria-label="Sprite sheet at 2x: machines, belt and inserter, plant growth stages, characters and vehicles">', DEFS]
s.append('<rect width="1280" height="720" fill="#2d2d2e"/>')
s.append('<g fill="#3a3a3b" opacity=".6">' + ''.join(f'<rect x="{x}" y="{y}" width="32" height="32" fill="none" stroke="#454546"/>' for x in range(0, 1280, 32) for y in range(0, 720, 32)) + '</g>')
s.append('<text x="40" y="44" font-family="Titillium Web" font-size="22" font-weight="700" fill="#e39827">SPRITE SHEET · shown at 2×</text><text x="40" y="66" font-family="Titillium Web" font-size="13" fill="#a9a6a0">Top-down, lit from upper-left, soft drop shadow, 1px dark outlines, readable at 32 px per tile</text>')


def cell(x, y, w, h, title, inner, sc=2, ox=0, oy=0, bg='#8a8e8a'):
    o = f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{bg}" stroke="#1a1a1a" stroke-width="2"/>'
    o += f'<g transform="translate({x+ox} {y+oy}) scale({sc})">{inner}</g>'
    o += f'<text x="{x+8}" y="{y+h+16}" font-family="Titillium Web" font-size="12" font-weight="600" fill="#e8e6e0">{title}</text>'
    return o


# row 1: machines
s.append(cell(40, 90, 212, 212, 'Dryer  (3×3)', dryer(8, 8), 2))
s.append(cell(272, 90, 212, 212, 'Cooker  (3×3)', cooker(8, 8), 2))
s.append(cell(504, 90, 212, 212, 'Packager  (3×3)', packager(8, 8), 2))
s.append(cell(736, 90, 212, 212, 'Belt + inserter + planter', belt_h(0, 106, 24) + inserter(38, 52, 180) + planter(4, 64, 98, 30, (3, 2)), 2, 0, 20))
s.append(cell(968, 90, 272, 212, 'Turret · crate · barrel · pole', turret(30, 36, -20, False) + crate(72, 30, 28, 5) + crate(100, 44, 24, -8) + barrel(130, 30) + barrel(130, 58, '#7a4a3a') + pole(164, 30) + sprinkler(70, 84, False) + leaf_plant(112, 92, 3, 1.3), 1.5, 4, 20))
# row 2: plant stages + planter
for i, st in enumerate(range(4)):
    s.append(cell(40 + i * 150, 350, 134, 134, ['Stage 0 · sprout', 'Stage 1 · young', 'Stage 2 · mature', 'Stage 3 · ready to harvest'][i], '<rect width="70" height="70" fill="#6b5030"/><rect width="70" height="70" fill="url(#tilled)" opacity=".8"/>' + leaf_plant(35, 35, st, 1.9), 1.9, 0, 0, '#6b5030'))
s.append(cell(660, 350, 290, 134, 'Planter bed with sprinkler', planter(8, 14, 132, 40, (3, 3, 2, 1)) + sprinkler(74, 74, True), 2, 0, 10))
s.append(cell(970, 350, 270, 134, 'Items on belt', ''.join(bundle(14 + i * 30, 24 + (i % 2) * 12) for i in range(4)) + '<g transform="translate(0 52)">' + ''.join(crate(20 + i * 30, 10, 20, i * 4) for i in range(4)) + '</g>', 2, 0, 4, '#474a50'))
# row 3: pawns + vehicles
chars = [('You', pawn(40, 40, '#e0b48a', '#2f241a', '#d8cba5', '#8a7f5a', 'hardhat', 'wrench', 1.7)),
         ('Co-op partner', pawn(40, 40, '#8a5a3a', '#14100c', '#3c6ea0', '#274a6e', 'hardhat', 'box', 1.7)),
         ('Guard', pawn(40, 40, '#d8aa80', '#222', '#27303a', '#444d57', 'cap', 'gun', 1.7)),
         ('Rival thug', pawn(40, 40, '#d8aa80', '#111', '#8a2a26', '#5a1816', 'bandana', 'bat', 1.7)),
         ('Farmer', pawn(40, 40, '#c8946a', '#5a4020', '#6b5a3a', '#4a3e26', 'straw', 'fork', 1.7)),
         ('Detective', pawn(40, 40, '#e0b48a', '#3a2a1c', '#6a5a4a', '#3a2e24', 'cap', None, 1.7))]
for i, (nm, g) in enumerate(chars):
    s.append(cell(40 + i * 118, 540, 106, 150, nm, g, 1.4, 12, 14, '#7e8a6a'))
s.append(cell(760, 540, 220, 150, 'Delivery van', truck(110, 70, 0, '#d9d6cc', '#3f6e9c', 'SUDS&amp;DUDS'), 1.3, -20, 10, '#45484c'))
s.append(cell(1000, 540, 240, 150, 'Police cruiser', car_police(60, 36, 0), 2, 0, 10, '#45484c'))
s.append('</svg>')
open('/tmp/claude-0/s/183111685577/scratchpad/art/project/Sprites.dc.html', 'w').write(wrap('Sprite sheet', ''.join(s), 1280, 720))
