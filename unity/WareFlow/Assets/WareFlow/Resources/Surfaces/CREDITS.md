# WareFlow surface textures: credits

The photo-scanned surfaces in WareFlow come from Poly Haven (https://polyhaven.com), whose textures are released
under CC0 1.0 (public domain dedication: https://polyhaven.com/license). No attribution is required; the scan
authors are credited here anyway, with thanks.

| Surface in the game | Poly Haven set | Scanned by | Size in the world | Source |
| --- | --- | --- | --- | --- |
| Concrete floors, aprons, kerbs | Concrete Floor Worn 001 | Dimitrios Savva, Rico Cilliers | 3.0 m | https://polyhaven.com/a/concrete_floor_worn_001 |
| Asphalt yards and roads | Asphalt 04 | Jenelle van Heerden, Sergej Majboroda | 4.04 m | https://polyhaven.com/a/asphalt_04 |
| Wall cladding and roof sheets | Box Profile Metal Sheet | Amal Kumar | 2.0 m | https://polyhaven.com/a/box_profile_metal_sheet |
| Pallets and timber | Rough Wood | Rob Tuytel | 0.5 m | https://polyhaven.com/a/rough_wood |
| Lawns, verges, hedges, trees | Leafy Grass | Charlotte Baglioni | 2.0 m | https://polyhaven.com/a/leafy_grass |
| Block walls | Concrete Block Wall | Charlotte Baglioni | 2.0 m | https://polyhaven.com/a/concrete_block_wall |
| Gravel and planters | Clean Pebbles | Dario Barresi, Charlotte Baglioni | 2.0 m | https://polyhaven.com/a/clean_pebbles |

How they were changed: each set's colour, roughness, normal (OpenGL) and ambient-occlusion maps (2K JPEG, Asphalt 04
at 1K; downloaded 9 November 2026, every file checked against Poly Haven's published MD5) were packed by
`Game/Editor/SurfacePhotos.cs` into one 1024-pixel image per set in this folder: the colour turned to brightness
alone (the game's own colours give the hue), high-passed so the tile never shows its repeat, the roughness turned to
a gloss offset, and the normal map's x and y kept. The downloads themselves are not part of the game or of the
repository.
