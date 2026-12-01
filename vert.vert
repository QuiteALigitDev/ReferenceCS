#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec2 aTexCoord;

out vec2 texCoord;

uniform vec2 uCenter; 
uniform vec2 uSize; 
uniform vec2 uView;

void main(void)
{
    vec2 px = uCenter + vec2(aPosition.x, -aPosition.y) * (uSize * 0.5);
    gl_Position = vec4(px.x / uView.x * 2.0 - 1.0, 1.0 - px.y / uView.y * 2.0, 0.0, 1.0);
    texCoord = vec2(aTexCoord.x, 1.0 - aTexCoord.y);
}