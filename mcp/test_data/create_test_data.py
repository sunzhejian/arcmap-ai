"""Generate a tiny real point Shapefile with pyshp for ArcMap integration tests."""
from pathlib import Path

import shapefile

root = Path(__file__).parent
path = root / "test_cities.shp"
writer = shapefile.Writer(str(path), shapeType=shapefile.POINT, encoding="utf-8")
writer.field("NAME", "C", size=40)
writer.point(126.63, 45.75)
writer.record("测试城")
writer.close()
path.with_suffix(".prj").write_text(
    'GEOGCS["GCS_WGS_1984",DATUM["D_WGS_1984",SPHEROID["WGS_1984",6378137.0,298.257223563]],'
    'PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]]', encoding="ascii"
)
path.with_suffix(".cpg").write_text("UTF-8", encoding="ascii")
print(path)
