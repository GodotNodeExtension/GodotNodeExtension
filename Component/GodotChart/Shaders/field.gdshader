shader_type canvas_item;
render_mode unshaded, blend_mix;

// Draws a scalar field: the value grid and the colour ramp arrive as textures and the GPU does the two lookups
// the CPU would otherwise do per pixel. The ramp is a GradientTexture1D, so the page chooses the look with the
// gradient's own interpolation mode - Linear for a continuous field, Constant for the flat bands a printed
// weather map is made of.

uniform sampler2D field_texture : filter_linear, repeat_disable;
uniform sampler2D ramp_texture : filter_linear, repeat_disable;
uniform float value_min = 0.0;
uniform float value_max = 1.0;
uniform float field_opacity : hint_range(0.0, 1.0) = 1.0;
// Samples the field has no value for are written below the range (a texture cannot carry a NaN): with this on
// they come out transparent, so the map under the field stays visible in a hole.
uniform bool holes_are_transparent = true;

void fragment() {
	float value = texture(field_texture, UV).r;
	// No early return: a fragment function has to end by writing COLOR.
	bool hole = holes_are_transparent && value < value_min;
	float span = max(value_max - value_min, 0.000001);
	float t = clamp((value - value_min) / span, 0.0, 1.0);
	vec4 ramp = texture(ramp_texture, vec2(t, 0.5));
	COLOR = hole ? vec4(0.0) : vec4(ramp.rgb, ramp.a * field_opacity);
}
