// People's skin, clothes, leather and hair (D164). What a spot is: AvatarLab's people have a mask beside their texture
// (Assets/People/AvatarLab/masks, a grey step per kind), the brick people one kind per material (PersonShading).
// CUSTOM0 and CUSTOM1 are the spot's place and direction on the body standing at rest, in metres: patterns stay on the cloth when it bends.
// Uniforms: one per line.

uniform vec4 albedo : source_color = vec4(1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_tex : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D kind_tex : filter_nearest, repeat_enable;
uniform sampler2D albedo_near : source_color, filter_nearest, repeat_enable;	// the brick people's painted faces are pixels, and stay so
uniform bool textured = false;	// with normal, orm and kind textures
uniform float kind = 0.0;	// without them: 0 anything hard, 1 skin, 2 cloth, 3 leather, 4 hair
uniform float rough = 0.8;
uniform vec3 head = vec3(0.0, 1.5, 0.0);	// the head bone at rest
uniform float weave = 1.0;	// threads, for clothes with no texture of their own
uniform float dust = 0.35;	// the road on trouser legs and boots

varying vec3 rest_at;
varying vec3 rest_normal;
varying float broad;	// slow unevenness, 0 to 1; made per vertex, which costs next to nothing
varying vec3 creep;	// for light(): how far light comes round the edge; red furthest in skin
varying float fuzz;

float hash3(vec3 p) {
	p = fract(p * 0.3183099 + 0.1);
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float noise3(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash3(i), hash3(i + vec3(1.0, 0.0, 0.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 0.0)), hash3(i + vec3(1.0, 1.0, 0.0)), f.x), f.y),
		mix(mix(hash3(i + vec3(0.0, 0.0, 1.0)), hash3(i + vec3(1.0, 0.0, 1.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 1.0)), hash3(i + vec3(1.0, 1.0, 1.0)), f.x), f.y), f.z);
}

void vertex() {
	rest_at = CUSTOM0.xyz;
	rest_normal = CUSTOM1.xyz;
	broad = noise3(CUSTOM0.xyz * 7.0) * 0.65 + noise3(CUSTOM0.xyz * 19.0) * 0.35;
#ifdef FP_ARMS
	keep = arms(VERTEX, BONE_INDICES, BONE_WEIGHTS);
#endif
}

void fragment() {
#ifdef FP_ARMS
	if (keep < 0.5) discard;
#endif
	float k = textured ? floor(texture(kind_tex, UV).r * 5.1 + 0.5) : kind;
	float skin = k == 1.0 ? 1.0 : 0.0;
	float cloth = k == 2.0 ? 1.0 : 0.0;
	float leather = k == 3.0 ? 1.0 : 0.0;
	float hair = k == 4.0 ? 1.0 : 0.0;
	vec3 c = (textured ? texture(albedo_tex, UV).rgb : texture(albedo_near, UV).rgb) * albedo.rgb;
	vec3 n = NORMAL;
	float r = rough;
	float metal = 0.0;
	if (textured) {
		vec3 t = texture(normal_tex, UV).xyz * 2.0 - 1.0;
		t.z = sqrt(max(0.0, 1.0 - dot(t.xy, t.xy)));
		n = normalize(TANGENT * t.x + BINORMAL * t.y + NORMAL * t.z);
		vec3 orm = texture(orm_tex, UV).rgb;
		AO = orm.r;
		r = orm.g;
		metal = orm.b;
	}
	float edge = pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), 3.0);

	if (skin > 0.5) {
		// blood nearer the surface: cheeks, nose and ears, and the hands; never quite one flat colour
		vec3 f = rest_at - head;
		float level = (f.y - 0.085) / 0.04;
		float face = exp(-level * level) * (smoothstep(0.03, 0.10, f.z) + smoothstep(0.08, 0.11, abs(f.x)));
		float hands = smoothstep(0.62, 0.82, abs(rest_at.x));
		float red = clamp((textured ? face * 0.30 : 0.0) + hands * 0.25 + (broad - 0.5) * 0.4, 0.0, 1.0);
		c *= mix(vec3(1.0), vec3(1.03, 0.86, 0.82), red);
		c *= mix(vec3(1.0), vec3(1.05, 1.0, 0.97), edge);
		r = clamp(r - 0.16 + (broad - 0.5) * 0.12, 0.3, 1.0);
	}
	if (cloth > 0.5) {
		c *= 0.93 + 0.14 * broad;	// washed and worn unevenly
		if (!textured) {
			// threads over and under, 3 mm, gone before they would shimmer
			vec3 a = abs(rest_normal);
			vec2 u = a.y > a.x && a.y > a.z ? rest_at.xz : (a.x > a.z ? rest_at.zy : rest_at.xy);
			vec2 g = u * 330.0;
			float seen = weave * (1.0 - smoothstep(0.25, 0.9, max(fwidth(g).x, fwidth(g).y)));
			float over = mod(floor(g.x) + floor(g.y), 2.0);
			vec2 s = abs(fract(g) - 0.5) * 2.0;
			c *= 1.0 - seen * 0.14 * (over > 0.5 ? s.x * s.x : s.y * s.y);
		}
		c *= 1.0 + 0.35 * edge;	// loose fibres catch the light at the edge
		r = max(r, 0.88);
	}
	if (leather > 0.5) {
		c *= 0.90 + 0.20 * broad;
		r = clamp(r - 0.10 + (broad - 0.5) * 0.25, 0.3, 1.0);
	}
	if (skin < 0.5 && metal < 0.5) {
		float d = dust * (1.0 - smoothstep(0.02, 0.55, rest_at.y)) * smoothstep(0.25, 0.75, broad);
		c = mix(c, vec3(0.30, 0.25, 0.18), d);
		r = mix(r, 0.95, d);
	}
	ALBEDO = c;
	NORMAL = n;
	ROUGHNESS = r;
	METALLIC = metal;
	SPECULAR = skin > 0.5 ? 0.4 : (cloth > 0.5 ? 0.45 : 0.5);
	creep = skin * vec3(0.20, 0.12, 0.09) + cloth * vec3(0.10) + hair * vec3(0.15);
	fuzz = cloth * 0.35 + skin * 0.08;
}

void light() {
	float nl = dot(NORMAL, LIGHT);
	float nv = max(dot(NORMAL, VIEW), 0.001);
	vec3 half_way = normalize(VIEW + LIGHT);
	float nh = max(dot(NORMAL, half_way), 0.0);
	float vh = max(dot(VIEW, half_way), 0.0);
	vec3 soft = clamp((vec3(nl) + creep) / ((1.0 + creep) * (1.0 + creep)), 0.0, 1.0);
	float edge = pow(1.0 - nv, 3.0) * fuzz * clamp(nl + 0.4, 0.0, 1.0);
	DIFFUSE_LIGHT += (soft + edge) * ATTENUATION * LIGHT_COLOR / PI;
	float lit = max(nl, 0.0);
	float a = ROUGHNESS * ROUGHNESS;
	float d = nh * nh * (a * a - 1.0) + 1.0;
	float spread = a * a / (PI * d * d);
	float hide = 0.5 / mix(2.0 * lit * nv, lit + nv, a);
	vec3 f0 = mix(vec3(0.04), ALBEDO, METALLIC);
	vec3 f = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
	SPECULAR_LIGHT += lit * spread * hide * f * ATTENUATION * LIGHT_COLOR * SPECULAR_AMOUNT;
}
