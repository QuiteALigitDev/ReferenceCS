#version 330 core
out vec4 outputColor;
in vec2 texCoord;

uniform sampler2D texture0;
uniform vec2  uSize;
uniform float border;

void main()
{
    vec4 col = texture(texture0, texCoord);

    if (border > 0.0)
    {
        vec2 sizePx = uSize * 2.0;                        // full on-screen size
        vec2 d = min(texCoord, 1.0 - texCoord) * sizePx;  // pixel distance to nearest edge, per axis
        if (min(d.x, d.y) < border)
        {
            outputColor = vec4(0.2235,0.4431,0.3921, 0.8);
            return;
        }
    }

    outputColor = col;
}