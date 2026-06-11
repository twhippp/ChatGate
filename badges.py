"""Badge helper: return inline image HTML for tokens.
"""
import base64

_BADGES = {
    "m": "iVBORw0KGgoAAAANSUhEUgAAABIAAAASCAYAAABWzo5XAAAACXBIWXMAAAsTAAALEwEAmpwYAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAE5SURBVHgBpZQ/TgJBGMXfuNho4STGQhu3sLExMdRG0QPgDYweQFkPoOABzOoBhNhDgj0x0dpCGwtNGBpb1wIbimG+CQwssDOb5SWT+bPf/PZ7b5NlaHgnkAgBcGSTAEOZoe611cbHfIpyaSEXW+cId26nzlmDEOALaSD+0ibK21fWGieIL3I877X0PBfoWnXiL/uuMjuIcimpkUaJIFcuUS9C8HFp9rnJDpo/TVX0Z81F/HdQeDnU80h1T9IovQeS1O4KWRU1maTw607yp1U5vDccTC8GVqiLpGDJSuXzBuH3/cznBmSDzbYSl/Pz1zqP2G3lrZAYaLwbuiS6Qp8frO2r0FfgkgFV8w8GQjYKr0caRi84Xi86QbGwCXb6dmZsaMhGMTHgSdAvsv+LBpKCrAW0QGbJCPAqfZUtm2qML5G2AAAAAElFTkSuQmCC",
    "v": "iVBORw0KGgoAAAANSUhEUgAAABIAAAASCAYAAABWzo5XAAAACXBIWXMAAAsTAAALEwEAmpwYAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAADbSURBVHgBrZPNCoJAFIXPDAq5SVu1S8EWvUDP0xO0iLYJResg6GmkXqRFpC8QI23Nm0oEajnjzwfD/J177p1hhoW6vyBiRzCy0I6AAVsW6P49nTjohuA9mGRYHD2hlReGywlGh1lt0GN9xfMUFtYKFWn2AKY3hQzLc3PtTyNuaRif53kvI9deitqvkZllcQyootkGzI1bNSIRoylJFFeNxP6GKG2qlPW8blPVpGKkYvZvnzcR1yXhqpllldY+GvEJpLTJ7i77/YQeSI/GBLoTcMJrlQ3QFmKCkOze0FVcnXDbxtkAAAAASUVORK5CYII=",
    "s": "iVBORw0KGgoAAAANSUhEUgAAABIAAAASCAYAAABWzo5XAAAACXBIWXMAAAsTAAALEwEAmpwYAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAFPSURBVHgBpZK/SsNAHMe/FxpoOjRBh3SIpA7q1ri5tVCcXZytT5DBByj45wWEvIGOTmufQSoudrOCjeAQJ0OWKpWed4XExrO5kH6GcLnf7z6/3/04cqb2DinFOQgMFIL6BOSYnKq3I4DUsRyhIpO4wzbc5zYkGEpW1DmwYNQ1GLYGp2NlpSJT1OxupqSFRHE3MXZrFVt75qJ0sGH3KF/suOuwmyswnSoTVJBF8BjhK5zg6SZA3/NneyXMXaNslJCHGivG0VnBWJRc7XL3Dp/hN/LCc6/2H5L/RBQMotwynsNz+RlBNC+T8VciiDiUQN5RNBH2BFFZlw/cbFTlIv5eUtXZPEJ/nNrTbU0QCeUNu5II+t4I994L61JFo7OGVndjFqtt64IoeZC/Io0dsjC4eEP4OsZ/seH1uzBsLvrgOVgK6itTTI/4AkWhCNnn5Aff83MLIfHVAgAAAABJRU5ErkJggg==",
}


def get_badge_html(token, size=14):
    b64 = _BADGES.get(token)
    if b64:
        return f"<img src='data:image/png;base64,{b64}' width='{size}' height='{size}' style='vertical-align:middle;'> "
    if token == 'm':
        return "<span style='color:#9146FF;'>🛡️</span> "
    if token == 'v':
        return "<span style='color:#ffcc00;'>💎</span> "
    if token == 's':
        return "<span style='color:#FFD700;'>★</span> "
    return ''
