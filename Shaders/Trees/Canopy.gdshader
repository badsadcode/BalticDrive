shader_type spatial;
render_mode cull_disabled, specular_disabled;
uniform sampler2D pixel_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;   // smooth (D136): Lumen's 512 px leaves sparkled with nearest sampling (Tom: "very grainy")
uniform vec4 tint : source_color = vec4(1.0);
uniform float alpha_cut = 0.5;
global uniform float tree_a2c;   // 1: leaf edges by alpha to coverage (D136; --off=treea2c)
uniform float draw_range = 0.0;   // > 0: drawn only this near (shrubs, ground plants; D136)   // the material's own cutoff (Lumen's pack: 0.39, D136)
uniform vec3 player_world = vec3(0.0);
uniform vec2 player_screen = vec2(-10000.0);
uniform vec2 viewport_pixels = vec2(1280.0, 800.0);
uniform float clear_radius = 52.0;
// The crown as a volume (D136): its centre and radius in the model's own space (TreeCatalog measures the foliage);
// radius 0 = the old woodland pack, lit card by card.
uniform vec3 crown_centre = vec3(0.0);
uniform float crown_radius = 0.0;
varying vec3 crown_tint;
varying float crown_depth;
// Leaf translucency (rewrite world setting; 0 in the valley game, which never sets it).
global uniform float leaf_translucency;
global uniform vec4 sun_glow;
global uniform vec3 sun_dir_world;
// Wind (rewrite world; zero in the valley game, which never sets it): crowns sway, more toward the top.
global uniform vec4 wind;
#include "res://Shaders/Trees/WindSway.gdshaderinc"
#include "res://Shaders/Trees/TreeFade.gdshaderinc"
#include "res://Shaders/Trees/TreeSway.gdshaderinc"
#include "res://Shaders/Trees/TreeLook.gdshaderinc"
varying vec3 world_position;
void vertex() {
    // shrubs and ground plants only near the player (D136): past draw_range the whole plant collapses to a point
    if (draw_range > 0.0 && distance(CAMERA_POSITION_WORLD, MODEL_MATRIX[3].xyz) > draw_range) { VERTEX = vec3(0.0); }
    tree_lod_role = INSTANCE_CUSTOM.x; // detailed ↔ lighter model role (TreeFade.gdshaderinc)
    vec3 base = MODEL_MATRIX[3].xyz;
    crown_tint = tree_variation(base);
    crown_depth = 1.0;
    if (crown_radius > 0.0) {
        // round crowns: each leaf card's normal bends toward "out of the crown", so the crown is lit like a soft
        // ball (sunny side bright, far side shaded) instead of every card alike; inner leaves are deeper in shade
        vec3 out_dir = VERTEX - crown_centre;
        float r = length(out_dir);
        NORMAL = normalize(mix(NORMAL, out_dir / max(r, 0.001), 0.55));   // 0.8 flattened big cards (Tom: "something wrong with shading")
        crown_depth = smoothstep(0.15, 0.95, r / crown_radius);
    }
    vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 offset = tree_sway(base, wp, true);   // the whole tree, branches with it (TreeSway, D136)
    VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
    wp += offset;
    world_position = wp;
}
void fragment() {
    if (tree_fade_out(world_position, FRAGCOORD.xy, tree_ranges.x)) discard; // rewrite: hand-over to impostors
    if (tree_lod_out(world_position, FRAGCOORD.xy)) discard; // rewrite: detailed ↔ lighter model
    vec4 pixel = texture(pixel_map, UV) * tint;
    pixel.rgb *= COLOR.rgb * COLOR.rgb;   // Lumen's crowns carry their inner shade in the vertex colours (white elsewhere, D136)
    pixel.rgb *= crown_tint * mix(0.8, 1.0, crown_depth);
    AO = mix(0.7, 1.0, crown_depth);   // the sky's light doesn't reach the middle of a crown
    AO_LIGHT_AFFECT = 0.25;
    ALBEDO = pixel.rgb;
    ROUGHNESS = 0.93;
    // mipmapped alpha thins leaves out with distance (the mips average leaf and gap): give back coverage by how many
    // texels share a pixel (Ben Golus' alpha-test trick), so far crowns stay full instead of see-through (D136)
    vec2 texels = UV * vec2(textureSize(pixel_map, 0));
    float mip = max(0.0, 0.5 * log2(max(dot(dFdx(texels), dFdx(texels)), dot(dFdy(texels), dFdy(texels)))));
    // only a light boost, and only far off: at full strength the needles and the gaps between them averaged into
    // solid lozenges, every branch card a filled shape (Tom: "squary... square branches", D136)
    ALPHA = pixel.a * (1.0 + clamp(mip - 2.0, 0.0, 3.0) * 0.08);
    ALPHA_SCISSOR_THRESHOLD = alpha_cut;
    // leaf edges antialiased by the 4x MSAA samples (alpha to coverage) instead of cut hard: less grain and shimmer
    if (tree_a2c > 0.5) {
        ALPHA_ANTIALIASING_EDGE = alpha_cut;
        ALPHA_TEXTURE_COORDINATE = texels;
    }
    if (!FRONT_FACING && crown_radius <= 0.0) { NORMAL = -NORMAL; }   // round crowns: one normal for both faces
    // light through the leaves, more at the crown's thin edge than its thick middle
    BACKLIGHT = pixel.rgb * vec3(0.9, 1.08, 0.55) * leaf_translucency * mix(0.5, 1.25, crown_depth);
    {
        vec3 view_ray = normalize(world_position - CAMERA_POSITION_WORLD);
        float forward = pow(clamp(dot(view_ray, sun_dir_world), 0.0, 1.0), 5.0);
        EMISSION += pixel.rgb * vec3(0.95, 1.1, 0.5) * sun_glow.rgb * forward * leaf_translucency * 0.32 * 1.0;
    }
    vec3 toward_player = player_world - CAMERA_POSITION_WORLD;
    float player_distance = length(toward_player);
    float along_view = dot(world_position - CAMERA_POSITION_WORLD, normalize(toward_player));
    // A small pixel-dithered window only through foliage in front of the character.
    // Leaves behind the player, bark and branches keep their normal appearance.
    float radius = length(SCREEN_UV * viewport_pixels - player_screen) / clear_radius;
    if (along_view > 0.0 && along_view < player_distance - 0.45 && radius < 1.0) {
        float edge = smoothstep(0.72, 1.0, radius);
        float stipple = fract(dot(floor(FRAGCOORD.xy / 2.0), vec2(0.75487766, 0.56984029)));
        if (stipple > edge) { ALPHA = 0.0; }
    }
}