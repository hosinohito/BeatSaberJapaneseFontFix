Shader "TextMeshPro/Mobile/Distance Field" {
Properties {
_MainTex ("Font Atlas", 2D) = "white" {}
_FaceColor ("Face Color", Color) = (1,1,1,1)
_OutlineColor ("Outline Color", Color) = (0,0,0,1)
_OutlineWidth ("Outline Width", Float) = 0
_OutlineSoftness ("Soft", Float) = 0
_GradientScale ("Gradient Scale", Float) = 5
_TextureWidth ("Texture Width", Float) = 1024
_TextureHeight ("Texture Height", Float) = 1024
_WeightNormal ("Weight Normal", Float) = 0
_WeightBold ("Weight Bold", Float) = 0.5
_ScaleRatioA ("Scale Ratio A", Float) = 1
_ScaleRatioB ("Scale Ratio B", Float) = 1
_ScaleRatioC ("Scale Ratio C", Float) = 1
_FaceDilate ("Face Dilate", Float) = 0
_ScaleX ("Scale X", Float) = 1
_ScaleY ("Scale Y", Float) = 1
_PerspectiveFilter ("Perspective Filter", Float) = 0.875
_Sharpness ("Sharpness", Float) = 0
_Padding ("Padding", Float) = 0
_MaskCoord ("Mask Coord", Vector) = (0,0,0,0)
}
SubShader {
 Tags {"Queue"="Transparent" "RenderType"="Transparent"}
 Pass { CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
 v2f vert(appdata_base v){v2f o;o.pos=UnityObjectToClipPos(v.vertex);o.uv=v.texcoord;return o;}
 fixed4 frag(v2f i):SV_Target{return tex2D(_MainTex,i.uv);}
 ENDCG }
}}
